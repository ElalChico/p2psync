// ==============================================================================
// P2PSync - SERVIDOR (server.exe) - VENTANA GUI
// - Muestra la clave al instante.
// - Comparte la carpeta automáticamente al iniciar (se puede desactivar).
// - Inicio automático con Windows por defecto (se puede desactivar).
// - Barra de progreso mientras configura carpeta compartida / firewall.
// ==============================================================================
using System;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace P2P
{
    public static class ServerMain
    {
        static System.Threading.Mutex s_mutex;
        [STAThread]
        public static int Main(string[] args)
        {
            // Capturar cualquier error y dejarlo registrado en vez de cerrarse
            AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
            {
                try
                {
                    string msg = e.ExceptionObject == null ? "(desconocido)" : e.ExceptionObject.ToString();
                    File.AppendAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "server-error.log"),
                        "[" + DateTime.Now + "]\r\n" + msg + "\r\n\r\n");
                }
                catch { }
            };
            Application.ThreadException += delegate(object s, System.Threading.ThreadExceptionEventArgs e)
            {
                try
                {
                    File.AppendAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "server-error.log"),
                        "[" + DateTime.Now + "] (UI)\r\n" + e.Exception + "\r\n\r\n");
                    MessageBox.Show("Ocurrió un error (registrado en server-error.log):\r\n\r\n" + e.Exception.Message,
                        "P2PSync", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                catch { }
            };

            if (!Sys.IsAdmin())
            {
                Sys.SelfElevate();
                return 0;
            }

            // Una sola instancia del servidor a la vez
            bool nueva;
            s_mutex = new System.Threading.Mutex(true, "P2PSyncServerUnico", out nueva);
            if (!nueva)
            {
                MessageBox.Show("El servidor P2PSync ya esta en ejecucion (bandeja del sistema).", "P2PSync", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return 0;
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new ServerForm(args));
            return 0;
        }
    }

    public class ServerForm : Form
    {
        Config Cfg;
        string CfgPath;
        Label lblCode, lblStatus, lblFolder, lblIp;
        Label lblLuzActivo, lblLuzCliente, lblLuzSync, lblLuzPend;
        ProgressBar progress;
        RichTextBox log;
        RichTextBox logFiles;
        CheckBox chkAutoShare, chkAutoStart;
        Button btnFolder, btnNewCode, btnCopy, btnShareNow;
        Button btnPausa;
        static bool s_pausado;
        static bool s_clienteVisto;
        bool busy;
        NotifyIcon tray;
        bool reallyExit;
        // Varias PCs pueden sincronizar a la vez: serializa las operaciones de archivo
        static object FileLock = new object();

        public ServerForm(string[] args)
        {
            CfgPath = Config.ResolvePath("server-config.txt");
            Cfg = Config.Load(CfgPath);
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--folder" && i + 1 < args.Length) Cfg.Folder = args[i + 1];
                else if (args[i] == "--new-code") Cfg.Code = "";
            }
            if (string.IsNullOrEmpty(Cfg.Code)) Cfg.Code = GenerateCode();
            Cfg.Save(CfgPath);

            BuildUi();
            StartListeners();

            Shown += delegate
            {
                Console.SetOut(new RichLogWriter(log));
                // Acceso directo en el escritorio (se crea solo si falta)
                Sys.EnsureShortcut(Application.ExecutablePath, "P2PSync Servidor", "P2PSync - Servidor (compartir carpeta)");
                UpdateIpLabel();
                InitAsync();
            };
        }

        // ----------------------------------------------------------------------
        // Interfaz
        // ----------------------------------------------------------------------
        void BuildUi()
        {
            Text = "P2PSync - Servidor";
            Width = 760;
            Height = 640;
            FormBorderStyle = FormBorderStyle.Sizable;
            MaximizeBox = true;
            MinimumSize = new Size(760, 620);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(18, 22, 30);
            ForeColor = Color.White;
            Font = new Font("Segoe UI", 9f);

            Label title = new Label();
            title.Text = "P2PSync · Servidor";
            title.Font = new Font("Segoe UI", 15f, FontStyle.Bold);
            title.ForeColor = Color.FromArgb(120, 220, 140);
            title.SetBounds(20, 15, 400, 35);
            Controls.Add(title);

            lblIp = new Label();
            lblIp.Font = new Font("Consolas", 10f, FontStyle.Bold);
            lblIp.ForeColor = Color.FromArgb(120, 200, 255);
            lblIp.TextAlign = ContentAlignment.MiddleRight;
            lblIp.SetBounds(400, 20, 320, 22);
            Controls.Add(lblIp);

            Label lblClave = new Label();
            lblClave.Text = "CLAVE DE CONEXIÓN (escríbela en la otra PC):";
            lblClave.SetBounds(20, 60, 420, 20);
            lblClave.ForeColor = Color.Silver;
            Controls.Add(lblClave);

            lblCode = new Label();
            lblCode.Text = Cfg.Code;
            lblCode.Font = new Font("Consolas", 26f, FontStyle.Bold);
            lblCode.ForeColor = Color.FromArgb(120, 220, 140);
            lblCode.SetBounds(20, 82, 420, 50);
            Controls.Add(lblCode);

            btnCopy = MakeButton("Copiar", 460, 88, 90);
            btnCopy.Click += delegate
            {
                try { Clipboard.SetText(Cfg.Code); SetStatus("Clave copiada al portapapeles."); } catch { }
            };
            Controls.Add(btnCopy);

            btnNewCode = MakeButton("Regenerar clave", 556, 88, 160);
            btnNewCode.Click += delegate
            {
                Cfg.Code = GenerateCode();
                Cfg.Save(CfgPath);
                lblCode.Text = Cfg.Code;
                SetStatus("Clave regenerada. Deberás configurarla de nuevo en la otra PC.");
                if (chkAutoShare.Checked) SetupAsync();
            };
            Controls.Add(btnNewCode);

            lblFolder = new Label();
            lblFolder.SetBounds(20, 145, 560, 20);
            lblFolder.ForeColor = Color.Silver;
            UpdateFolderLabel();
            Controls.Add(lblFolder);

            btnFolder = MakeButton("Elegir carpeta...", 590, 140, 130);
            btnFolder.Click += delegate
            {
                FolderBrowserDialog dlg = new FolderBrowserDialog();
                dlg.Description = "Elige la carpeta a compartir";
                dlg.SelectedPath = Cfg.Folder;
                if (dlg.ShowDialog() == DialogResult.OK)
                {
                    Cfg.Folder = dlg.SelectedPath;
                    Cfg.Save(CfgPath);
                    UpdateFolderLabel();
                    if (chkAutoShare.Checked) SetupAsync();
                }
            };
            Controls.Add(btnFolder);

            chkAutoShare = new CheckBox();
            chkAutoShare.Text = "Compartir automáticamente (al iniciar y al cambiar de carpeta)";
            chkAutoShare.Checked = Cfg.AutoShare;
            chkAutoShare.ForeColor = Color.White;
            chkAutoShare.SetBounds(20, 175, 500, 22);
            chkAutoShare.CheckedChanged += delegate { Cfg.AutoShare = chkAutoShare.Checked; Cfg.Save(CfgPath); };
            Controls.Add(chkAutoShare);

            chkAutoStart = new CheckBox();
            chkAutoStart.Text = "Iniciar con Windows (arranca solo al encender la PC)";
            chkAutoStart.Checked = Cfg.AutoStart;
            chkAutoStart.ForeColor = Color.White;
            chkAutoStart.SetBounds(20, 200, 500, 22);
            chkAutoStart.CheckedChanged += delegate
            {
                Cfg.AutoStart = chkAutoStart.Checked;
                Cfg.Save(CfgPath);
                ApplyAutoStart();
            };
            Controls.Add(chkAutoStart);

            btnShareNow = MakeButton("Compartir / Reparar", 590, 172, 130);
            btnShareNow.Click += delegate { SetupAsync(); };
            Controls.Add(btnShareNow);

            btnPausa = MakeButton("Pausar", 590, 200, 130);
            btnPausa.Click += delegate
            {
                s_pausado = !s_pausado;
                if (s_pausado)
                {
                    btnPausa.Text = "Reanudar";
                    SetStatus("PAUSADO: no se atienden conexiones. Pulsa 'Reanudar' para continuar.");
                    SetLuz("activo", Color.FromArgb(255, 200, 90));
                    SetLuz("cliente", Color.FromArgb(90, 90, 90));
                    Console.WriteLine("   PAUSADO: las conexiones nuevas serán rechazadas.");
                }
                else
                {
                    btnPausa.Text = "Pausar";
                    SetStatus("Reanudado: atendiendo conexiones.");
                    SetLuz("activo", Color.FromArgb(120, 220, 140));
                    SetLuz("cliente", s_clienteVisto ? Color.FromArgb(120, 220, 140) : Color.FromArgb(90, 90, 90));
                    Console.WriteLine("   Reanudado.");
                }
            };
            Controls.Add(btnPausa);

            lblStatus = new Label();
            lblStatus.Text = "Iniciando...";
            lblLuzActivo = MakeLuz("Activo", 20, 110);
            Controls.Add(lblLuzActivo);
            lblLuzCliente = MakeLuz("Cliente conectado", 140, 185);
            Controls.Add(lblLuzCliente);
            lblLuzSync = MakeLuz("Sincronizando", 335, 150);
            Controls.Add(lblLuzSync);
            lblLuzPend = MakeLuz("CLI pendientes", 495, 170);
            Controls.Add(lblLuzPend);
            lblStatus.SetBounds(20, 252, 700, 20);
            lblStatus.ForeColor = Color.FromArgb(120, 220, 140);
            Controls.Add(lblStatus);

            progress = new ProgressBar();
            progress.SetBounds(20, 274, 700, 16);
            progress.Style = ProgressBarStyle.Marquee;
            progress.MarqueeAnimationSpeed = 25;
            progress.Visible = false;
            Controls.Add(progress);

            log = new RichTextBox();
            log.ReadOnly = true;
            log.ScrollBars = RichTextBoxScrollBars.Vertical;
            log.BackColor = Color.FromArgb(10, 12, 16);
            log.ForeColor = Color.FromArgb(200, 210, 220);
            log.Font = new Font("Consolas", 8.5f);
            log.SetBounds(20, 296, 700, 150);
            log.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            Controls.Add(log);

            Label lblFiles = new Label();
            lblFiles.Text = "ARCHIVOS SINCRONIZÁNDOSE (↓ recibe del cliente · ↑ envía al cliente):";
            lblFiles.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
            lblFiles.ForeColor = Color.Silver;
            lblFiles.SetBounds(20, 452, 600, 18);
            Controls.Add(lblFiles);

            logFiles = new RichTextBox();
            logFiles.ReadOnly = true;
            logFiles.WordWrap = false;
            logFiles.ScrollBars = RichTextBoxScrollBars.Both;
            logFiles.BackColor = Color.FromArgb(10, 12, 16);
            logFiles.ForeColor = Color.FromArgb(140, 230, 170);
            logFiles.Font = new Font("Consolas", 8.5f);
            logFiles.SetBounds(20, 474, 700, 100);
            logFiles.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            Controls.Add(logFiles);

            SetupTray();
            FormClosing += delegate(object s, FormClosingEventArgs e)
            {
                Cfg.Save(CfgPath);
                // Al cerrar la ventana NO se corta la conexión: queda en segundo plano
                if (!reallyExit && e.CloseReason == CloseReason.UserClosing)
                {
                    e.Cancel = true;
                    Hide();
                    tray.ShowBalloonTip(2000, "P2PSync Servidor",
                        "Sigue funcionando en segundo plano. Clic derecho en el ícono para abrir o salir.",
                        ToolTipIcon.Info);
                }
                else
                {
                    if (tray != null) tray.Visible = false;
                }
            };
        }

        void SetupTray()
        {
            tray = new NotifyIcon();
            tray.Icon = Sys.MakeTrayIcon();
            tray.Text = "P2PSync - Servidor (segundo plano)";
            tray.Visible = true;
            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Items.Add("Abrir ventana", null, delegate
            {
                Show();
                WindowState = FormWindowState.Normal;
                Activate();
            });
            menu.Items.Add("Salir (cerrar servidor)", null, delegate
            {
                reallyExit = true;
                Close();
            });
            tray.ContextMenuStrip = menu;
            tray.DoubleClick += delegate
            {
                Show();
                WindowState = FormWindowState.Normal;
                Activate();
            };
        }

        Button MakeButton(string text, int x, int y, int w)
        {
            Button b = new Button();
            b.Text = text;
            b.SetBounds(x, y, w, 26);
            b.FlatStyle = FlatStyle.Flat;
            b.BackColor = Color.FromArgb(40, 48, 60);
            b.ForeColor = Color.White;
            b.FlatAppearance.BorderColor = Color.FromArgb(80, 90, 105);
            return b;
        }

        void UpdateIpLabel()
        {
            try
            {
                lblIp.Text = "IP: " + Sys.LocalIp() + "  ·  \\\\" + Environment.MachineName + "\\" + Cfg.ShareName;
            }
            catch { }
        }

        Label MakeLuz(string nombre, int x, int w)
        {
            Label l = new Label();
            l.Text = "● " + nombre;
            l.SetBounds(x, 232, w, 20);
            l.ForeColor = Color.FromArgb(90, 90, 90);
            l.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
            return l;
        }

        void SetLuz(string cual, Color color)
        {
            try
            {
                Invoke((MethodInvoker)delegate
                {
                    Label l = cual == "activo" ? lblLuzActivo : cual == "cliente" ? lblLuzCliente : cual == "sync" ? lblLuzSync : lblLuzPend;
                    if (l != null) l.ForeColor = color;
                });
            }
            catch { }
        }
        void UpdateFolderLabel()
        {
            lblFolder.Text = "Carpeta compartida: " + (string.IsNullOrEmpty(Cfg.Folder) ? "(sin elegir)" : Cfg.Folder);
        }

        void SetStatus(string s)
        {
            try
            {
                if (lblStatus.IsHandleCreated)
                    lblStatus.Invoke((MethodInvoker)delegate
                    {
                        lblStatus.Text = s;
                        Color col = Color.FromArgb(120, 220, 140);
                        string low = s.ToLowerInvariant();
                        if (low.Contains("pausa") || low.Contains("desactivado") || low.Contains("aviso"))
                            col = Color.FromArgb(255, 200, 90);
                        else if (low.Contains("error") || low.Contains("no existe") || low.Contains("sin compartir"))
                            col = Color.FromArgb(255, 110, 110);
                        lblStatus.ForeColor = col;
                    });
            }
            catch { }
        }

        // ----------------------------------------------------------------------
        // Flujo inicial
        // ----------------------------------------------------------------------
        void InitAsync()
        {
            ApplyAutoStart();
            if (string.IsNullOrEmpty(Cfg.Folder))
            {
                Console.WriteLine("[INFO] Aun no hay carpeta compartida. Pulsa 'Elegir carpeta...'.");
                SetStatus("Sin compartir: elige la carpeta a compartir.");
            }
            else if (!Directory.Exists(Cfg.Folder))
            {
                Console.WriteLine("[AVISO] La carpeta guardada ya no existe: " + Cfg.Folder);
                Console.WriteLine("        Pulsa 'Elegir carpeta...' para indicar la nueva ubicacion.");
                SetStatus("La carpeta configurada no existe. Elige otra.");
            }
            else if (chkAutoShare.Checked)
            {
                SetupAsync();
            }
            else
            {
                SetStatus("Compartir automatico desactivado. Pulsa 'Compartir / Reparar'.");
            }
        }



        // ----------------------------------------------------------------------
        // Compartir (en segundo plano, con progreso animado)
        // ----------------------------------------------------------------------
        void SetupAsync()
        {
            if (busy) return;
            if (string.IsNullOrEmpty(Cfg.Folder))
            {
                Console.WriteLine("   [AVISO] Primero elige la carpeta a compartir con 'Elegir carpeta...'");
                return;
            }
            busy = true;
            progress.Visible = true;
            btnShareNow.Enabled = false;
            SetStatus("Configurando carpeta compartida, permisos y firewall...");
            Thread t = new Thread(delegate()
            {
                try { SetupShare(); }
                catch (Exception ex) { Console.WriteLine("   [ERROR] " + ex.Message); }
                finally
                {
                    busy = false;
                    try
                    {
                        Invoke((MethodInvoker)delegate
                        {
                            progress.Visible = false;
                            btnShareNow.Enabled = true;
                            UpdateIpLabel();
                            SetStatus("Listo. Esperando conexión del cliente...");
                            SetLuz("activo", Color.FromArgb(120, 220, 140));
                        });
                    }
                    catch { }
                }
            });
            t.IsBackground = true;
            t.Start();
        }

        // ----------------------------------------------------------------------
        // Inicio con Windows
        // ----------------------------------------------------------------------
        void ApplyAutoStart()
        {
            string exe = Application.ExecutablePath;
            string output;
            if (chkAutoStart.Checked)
            {
                int rc = Sys.Run("schtasks.exe", "/create /tn \"P2PSync Server\" /tr \"\\\"" + exe + "\\\"\" /sc onlogon /rl highest /f", out output);
                if (rc == 0) SetStatus("Inicio automático activado.");
            }
            else
            {
                Sys.Run("schtasks.exe", "/delete /tn \"P2PSync Server\" /f", out output);
                SetStatus("Inicio automático desactivado.");
            }
        }

        // ----------------------------------------------------------------------
        // Clave
        // ----------------------------------------------------------------------
        string GenerateCode()
        {
            const string upper = "ABCDEFGHJKLMNPQRSTUVWXYZ";
            const string lower = "abcdefghjkmnpqrstuvwxyz";
            const string digits = "23456789";
            Random r = new Random(Guid.NewGuid().GetHashCode());
            StringBuilder raw = new StringBuilder();
            raw.Append(upper[r.Next(upper.Length)]);
            raw.Append(lower[r.Next(lower.Length)]);
            raw.Append(digits[r.Next(digits.Length)]);
            const string all = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghjkmnpqrstuvwxyz23456789";
            while (raw.Length < 12) raw.Append(all[r.Next(all.Length)]);
            char[] arr = raw.ToString().ToCharArray();
            for (int i = arr.Length - 1; i > 0; i--)
            {
                int j = r.Next(i + 1);
                char t = arr[i]; arr[i] = arr[j]; arr[j] = t;
            }
            string s = new string(arr);
            return s.Substring(0, 4) + "-" + s.Substring(4, 4) + "-" + s.Substring(8, 4);
        }

        // ----------------------------------------------------------------------
        // Compartir carpeta + cuenta + firewall
        // ----------------------------------------------------------------------
        void SetupShare()
        {
            string output;
            const string user = "p2psync";

            Console.WriteLine("-> Preparando cuenta de acceso...");
            int rc = Sys.Run("net.exe", "user " + user, out output);
            if (rc != 0)
            {
                Sys.Run("net.exe", "user " + user + " \"" + Cfg.Code + "\" /add /comment:\"P2PSync acceso compartido\"", out output);
                Sys.Run("net.exe", "localgroup users " + user + " /add", out output);
            }
            else
            {
                Sys.Run("net.exe", "user " + user + " \"" + Cfg.Code + "\"", out output);
            }
            Console.WriteLine("   [OK] Cuenta de acceso lista.");

            Console.WriteLine("-> Compartiendo carpeta...");
            Sys.Run("net.exe", "share " + Cfg.ShareName + " /delete /y", out output);
            rc = Sys.Run("net.exe", "share " + Cfg.ShareName + "=\"" + Cfg.Folder + "\" /GRANT:" + user + ",FULL", out output);
            if (rc != 0)
            {
                Console.WriteLine("   [ERROR] No se pudo compartir la carpeta:");
                Console.WriteLine("   " + output.Trim());
                return;
            }
            Console.WriteLine("   [OK] Compartida: \\\\" + Environment.MachineName + "\\" + Cfg.ShareName);

            Console.WriteLine("-> Ajustando permisos de la carpeta...");
            // Permiso directo sobre la carpeta SIN propagar a miles de archivos (rápido)
            Sys.Run("icacls.exe", "\"" + Cfg.Folder + "\" /grant " + user + ":F", out output);
            // La cuenta de acceso entra al grupo Administradores (acceso completo a los archivos)
            Sys.Run("powershell.exe", "-NoProfile -Command \"Add-LocalGroupMember -SID S-1-5-32-544 -Member 'p2psync' -ErrorAction SilentlyContinue\"", out output);
            Console.WriteLine("   [OK] Permisos ajustados.");

            if (!Util.CanWrite(Cfg.Folder))
            {
                Console.WriteLine("");
                Console.WriteLine("   [ADVERTENCIA] La carpeta compartida es de SOLO LECTURA.");
                Console.WriteLine("   La otra PC podrá ver archivos pero NO subir cambios.");
                Console.WriteLine("   Solución: clic derecho en la carpeta - Propiedades -");
                Console.WriteLine("   desmarcar 'Solo lectura' - Aplicar. O elegir otra carpeta.");
                Console.WriteLine("");
            }

            Console.WriteLine("-> Abriendo firewall (445, 7879, 7878)...");
            string[] rules = new string[]
            {
                "advfirewall firewall delete rule name=\"P2P-SMB-445\"",
                "advfirewall firewall add rule name=\"P2P-SMB-445\" dir=in action=allow protocol=TCP localport=445",
                "advfirewall firewall delete rule name=\"P2P-DISCOVERY\"",
                "advfirewall firewall add rule name=\"P2P-DISCOVERY\" dir=in action=allow protocol=UDP localport=" + Cfg.UdpPort,
                "advfirewall firewall delete rule name=\"P2P-HANDSHAKE\"",
                "advfirewall firewall add rule name=\"P2P-HANDSHAKE\" dir=in action=allow protocol=TCP localport=" + Cfg.Port
            };
            foreach (string r in rules) Sys.Run("netsh.exe", r, out output);
            Console.WriteLine("   [OK] Firewall permitido.");

            Sys.Run("powershell.exe", "-NoProfile -Command \"Get-NetConnectionProfile | Where-Object { $_.NetworkCategory -ne 'Private' } | Set-NetConnectionProfile -NetworkCategory Private\"", out output);
            Console.WriteLine("-> Todo configurado. IP local: " + Sys.LocalIp());
        }

        // ----------------------------------------------------------------------
        // Escucha: TCP (sincronización) + UDP (descubrimiento)
        // ----------------------------------------------------------------------
        void StartListeners()
        {
            Thread tcpThread = new Thread(delegate()
            {
                TcpListener listener = null;
                try
                {
                    listener = new TcpListener(IPAddress.Any, Cfg.Port);
                    listener.Start();
                }
                catch (Exception ex)
                {
                    Log("[AVISO] No se pudo escuchar en el puerto " + Cfg.Port + ": " + ex.Message);
                    Log("[AVISO] ¿Ya hay otra instancia del servidor abierta? Esta ventana puede cerrarse.");
                    return;
                }
                while (true)
                {
                    try
                    {
                        TcpClient tcp = listener.AcceptTcpClient();
                        if (s_pausado) { tcp.Close(); continue; }
                        ThreadPool.QueueUserWorkItem(delegate(object o) { HandleClient((TcpClient)o); }, tcp);
                    }
                    catch { }
                }
            });
            tcpThread.IsBackground = true;
            tcpThread.Start();

            Thread udpThread = new Thread(delegate()
            {
                UdpClient udp = null;
                try
                {
                    udp = new UdpClient(Cfg.UdpPort);
                    udp.EnableBroadcast = true;
                }
                catch (Exception ex)
                {
                    Log("[AVISO] No se pudo escuchar el descubrimiento UDP " + Cfg.UdpPort + ": " + ex.Message);
                    return;
                }
                IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                while (true)
                {
                    try
                    {
                        byte[] data = udp.Receive(ref remote);
                        string msg = Encoding.UTF8.GetString(data);
                        if (msg.Trim() == "P2P-DISCOVER")
                        {
                            byte[] resp = Encoding.UTF8.GetBytes("P2P-SERVER|" + Environment.MachineName + "|" + Sys.LocalIp() + "|" + Cfg.Port);
                            udp.Send(resp, resp.Length, remote);
                        }
                    }
                    catch { }
                }
            });
            udpThread.IsBackground = true;
            udpThread.Start();
        }

        void Log(string msg)
        {
            Console.WriteLine("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + msg);
        }

        void LogFile(string linea)
        {
            try
            {
                if (logFiles.IsHandleCreated)
                    logFiles.Invoke((MethodInvoker)delegate
                    {
                        logFiles.AppendText(linea + "\r\n");
                        if (logFiles.Lines.Length > 1000) logFiles.Clear();
                        logFiles.SelectionStart = logFiles.TextLength;
                        logFiles.ScrollToCaret();
                    });
            }
            catch { }
        }

        void HandleClient(TcpClient tcp)
        {
            string remote = "?";
            try { remote = tcp.Client.RemoteEndPoint.ToString(); } catch { }
            Log("Conexión entrante de " + remote);
            try
            {
                using (Conn c = new Conn(tcp))
                {
                    string auth = c.ReadLine();
                    if (auth != "AUTH " + Cfg.Code)
                    {
                        c.WriteLine("DENIED");
                        Log("  RECHAZADO: clave incorrecta.");
                        return;
                    }
                    c.WriteLine("OK|share=" + Cfg.ShareName + "|host=" + Environment.MachineName);
                    Log("  Autenticado. Clave correcta.");
                    s_clienteVisto = true;
                    SetLuz("cliente", Color.FromArgb(120, 220, 140));

                    while (true)
                    {
                        string cmd = c.ReadLine();
                        if (cmd == null || cmd == "BYE") break;

                        if (cmd == "INFO")
                        {
                            c.WriteLine("ROOT|" + Cfg.Folder.Replace('\\', '/'));
                            c.WriteLine("END");
                        }
                        else if (cmd == "LIST" || cmd.StartsWith("LIST "))
                        {
                            string rel = cmd.Length > 5 ? cmd.Substring(5) : "";
                            string dir = Util.SafeJoin(Cfg.Folder, rel);
                            c.WriteLine("ROOT|" + Cfg.Folder.Replace('\\', '/'));
                            if (Directory.Exists(dir))
                            {
                                foreach (string d in Directory.GetDirectories(dir))
                                    c.WriteLine("L|D|" + Path.GetFileName(d));
                                foreach (string f in Directory.GetFiles(dir))
                                    c.WriteLine("L|F|" + Path.GetFileName(f));
                            }
                            c.WriteLine("END");
                        }
                        else if (cmd.StartsWith("MANIFEST "))
                        {
                            SetLuz("sync", Color.FromArgb(120, 220, 140));
                            DoManifest(c, cmd.Substring(9));
                            SetLuz("sync", Color.FromArgb(90, 90, 90));
                        }
                        else if (cmd.StartsWith("PUSH "))
                        {
                            SetLuz("sync", Color.FromArgb(120, 220, 140));
                            DoPush(c, cmd.Substring(5));
                            SetLuz("sync", Color.FromArgb(90, 90, 90));
                        }
                        else if (cmd.StartsWith("PULL "))
                        {
                            SetLuz("sync", Color.FromArgb(120, 220, 140));
                            DoPull(c, cmd.Substring(5));
                            SetLuz("sync", Color.FromArgb(90, 90, 90));
                        }
                        else if (cmd.StartsWith("PENDING "))
                        {
                            int nPend = 0;
                            int.TryParse(cmd.Substring(8), out nPend);
                            if (nPend > 0)
                            {
                                Log("  CLI tiene cambios pendientes: " + nPend);
                                SetLuz("pend", Color.FromArgb(255, 200, 90));
                            }
                            else
                            {
                                Log("  CLI sin cambios pendientes.");
                                SetLuz("pend", Color.FromArgb(90, 90, 90));
                            }
                        }
                        else if (cmd.StartsWith("DEL "))
                        {
                            DoDelete(c, cmd.Substring(4));
                        }
                        else
                        {
                            c.WriteLine("ERR|Comando desconocido");
                        }
                    }
                }
            }
            catch (System.IO.IOException)
            {
                // El cliente cerró la conexión: es normal, no es un error
                Log("  Cliente desconectado.");
            }
            catch (Exception ex)
            {
                Log("  Error con " + remote + ": " + ex.Message);
            }
            Log("Desconectado: " + remote);
            // La luz de cliente queda encendida: el cli abre conexion solo
            // durante cada sincronizacion; apagarla aqui la ocultaba casi siempre.
        }

        void DoManifest(Conn c, string relPath)
        {
            string dir = Util.SafeJoin(Cfg.Folder, relPath);
            Util.WalkStream(dir, delegate(FileEntry e) { c.WriteLine("M|" + e.ToLine()); });
            c.WriteLine("END");
        }

        void DoPush(Conn c, string relDest)
        {
            string dest = Util.SafeJoin(Cfg.Folder, relDest);
            try { Directory.CreateDirectory(dest); }
            catch (Exception ex)
            {
                c.WriteLine("ERR|No se puede crear la carpeta en el servidor: " + ex.Message);
                Log("  Push rechazado: " + ex.Message);
                return;
            }
            if (!Util.CanWrite(dest))
            {
                c.WriteLine("ERR|La carpeta del servidor es de SOLO LECTURA. En la PC servidor: clic derecho en la carpeta - Propiedades - desmarcar 'Solo lectura' - Aplicar. O compartir otra carpeta.");
                Log("  Push rechazado: carpeta de SOLO LECTURA.");
                return;
            }
            c.WriteLine("READY");

            int recibidos = 0;
            long bytes = 0;
            byte[] buf = new byte[81920];
            while (true)
            {
                string line = c.ReadLine();
                if (line == "DONE") break;
                if (!line.StartsWith("F|")) { c.WriteLine("ERR|Cabecera inválida"); return; }
                FileEntry e = FileEntry.FromLine(line.Substring(2));
                if (e == null) { c.WriteLine("ERR|Entrada inválida"); return; }
                string full = Util.SafeJoin(dest, e.Rel);
                string parent = Path.GetDirectoryName(full);
                if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);

                // Recibir los datos fuera del bloqueo (puede tardar por la red)
                string tmp = full + ".part-" + Guid.NewGuid().ToString("N");
                using (FileStream fs = new FileStream(tmp, FileMode.Create, FileAccess.Write))
                {
                    long left = e.Size;
                    while (left > 0)
                    {
                        int chunk = (int)Math.Min(buf.Length, left);
                        c.ReadExact(buf, chunk);
                        fs.Write(buf, 0, chunk);
                        left -= chunk;
                    }
                }

                // Verificar y reemplazar con bloqueo (varias PCs a la vez)
                bool ok = false;
                lock (FileLock)
                {
                    if (Util.Sha256File(tmp) == e.Hash)
                    {
                        if (File.Exists(full) && Util.Sha256File(full) != e.Hash)
                        {
                            string bak = full + ".server-old-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
                            File.Move(full, bak);
                            Log("  Versión del servidor conservada como: " + Path.GetFileName(bak));
                        }
                        if (File.Exists(full)) File.Delete(full);
                        File.Move(tmp, full);
                        ok = true;
                    }
                    else
                    {
                        File.Delete(tmp);
                    }
                }
                if (!ok)
                {
                    c.WriteLine("FAIL|" + e.Rel + "|hash");
                    Log("  FALLÓ verificación: " + e.Rel);
                    continue;
                }
                c.WriteLine("OK|" + e.Rel);
                LogFile("↓ Recibe: " + e.Rel + " (" + Util.Human(e.Size) + ")");
                recibidos++;
                bytes += e.Size;
            }
            Log("Push: " + recibidos + " archivos, " + Util.Human(bytes) + " -> " + relDest);
        }

        void DoPull(Conn c, string relSrc)
        {
            string src = Util.SafeJoin(Cfg.Folder, relSrc);
            System.Collections.Generic.List<FileEntry> list = Util.BuildManifest(src);
            foreach (FileEntry e in list) c.WriteLine("M|" + e.ToLine());
            c.WriteLine("END");
            c.ReadLine(); // SYNC
            byte[] buf = new byte[81920];
            int enviados = 0;
            long bytes = 0;
            foreach (FileEntry e in list)
            {
                string line = c.ReadLine();
                if (line == "DONE") break;
                if (line == null || !line.StartsWith("GET|")) continue;
                string reqRel = line.Substring(4);
                string full = Util.SafeJoin(src, reqRel);
                FileEntry fe = new FileEntry();
                fe.Rel = reqRel;
                FileStream fs = null;
                lock (FileLock)
                {
                    try
                    {
                        fs = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                        fe.Size = fs.Length;
                        fe.Hash = Util.Sha256File(full);
                    }
                    catch { fs = null; }
                }
                if (fs == null) { c.WriteLine("ERR|no existe"); continue; }
                c.WriteLine("F|" + fe.ToLine());
                using (fs)
                {
                    long left = fs.Length;
                    while (left > 0)
                    {
                        int chunk = (int)Math.Min(buf.Length, left);
                        int n = fs.Read(buf, 0, chunk);
                        if (n <= 0) break;
                        c.WriteBytes(buf, n);
                        left -= n;
                    }
                }
                c.Flush();
                c.ReadLine(); // OK/FAIL del cliente
                LogFile("↑ Envía: " + reqRel + " (" + Util.Human(fe.Size) + ")");
                enviados++;
                bytes += fe.Size;
            }
            Log("Pull: " + enviados + " archivos, " + Util.Human(bytes) + " <- " + relSrc);
        }

        void DoDelete(Conn c, string rel)
        {
            string full = Util.SafeJoin(Cfg.Folder, rel);
            if (File.Exists(full))
            {
                File.Delete(full);
                c.WriteLine("OK");
                Log("  Eliminado en servidor: " + rel);
            }
            else c.WriteLine("ERR|no existe");
        }
    }
}
