// ==============================================================================
// P2PSync - SERVIDOR (server.exe) - VENTANA GUI
// Modo MANUAL por defecto (no sincroniza solo).
// - Botón "Publicar → Cliente": sube cambios del servidor al cliente.
// - Botón "Sincronizar ← Cliente": trae cambios del cliente al servidor.
// - Dos terminales: cambios pendientes SERVIDOR→CLIENTE y CLIENTE→SERVIDOR.
// - Modo automático: FUSIONA cambios (no sobrescribe cambios no publicados del otro lado).
// Protocolo: TCP directo a IP+puerto con clave de 12 dígitos (sin net use, sin Z:).
// ==============================================================================
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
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
            // Debug: log al inicio
            try { File.AppendAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "server-debug.log"), "[" + DateTime.Now + "] Main inicio\r\n"); } catch { }

            AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
            {
                try { File.AppendAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "server-error.log"), "[" + DateTime.Now + "]\r\n" + (e.ExceptionObject == null ? "?" : e.ExceptionObject.ToString()) + "\r\n\r\n"); } catch { }
            };
            Application.ThreadException += delegate(object s, System.Threading.ThreadExceptionEventArgs e)
            {
                try { File.AppendAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "server-error.log"), "[" + DateTime.Now + "] (UI)\r\n" + e.Exception + "\r\n\r\n"); MessageBox.Show("Ocurrió un error (registrado en server-error.log):\r\n\r\n" + e.Exception.Message, "P2PSync", MessageBoxButtons.OK, MessageBoxIcon.Warning); } catch { }
            };

            // La app no requiere administrador: solo hace TCP y lectura/escritura
            // en las carpetas elegidas por el usuario.

            bool nueva;
            try { s_mutex = new System.Threading.Mutex(true, "Global\\P2PSyncServerUnico", out nueva); }
            catch { s_mutex = new System.Threading.Mutex(true, "P2PSyncServerUnico", out nueva); }
            try { File.AppendAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "server-debug.log"), "[" + DateTime.Now + "] Mutex creada, nueva=" + nueva + "\r\n"); } catch { }
            if (!nueva)
            {
                // Mutex ya existe: hay otra instancia corriendo (o un proceso zombi lo tiene).
                // Loguear y salir.
                try
                {
                    string logPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "server-mutex.log");
                    File.AppendAllText(logPath, "[" + DateTime.Now + "] Mutex ya existe, otra instancia en ejecucion o proceso zombi.\r\n");
                }
                catch { }
                return 0;
            }
            try { File.AppendAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "server-debug.log"), "[" + DateTime.Now + "] Iniciando Application.Run\r\n"); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new ServerForm(args));
            try { File.AppendAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "server-debug.log"), "[" + DateTime.Now + "] Application.Run finalizo\r\n"); } catch { }
            return 0;
        }

        public class Config
        {
            public string Code = "";
            public string Folder = "";
            public string ShareName = "P2PShare";
            public int Port = 7878;
            public int UdpPort = 7879;
            public string ServerIp = "";
            public string LocalFolder = "";
            public string RemoteSub = "";
            public string Drive = "";
            public bool AutoShare = true;
            public bool AutoStart = false; // iniciar con Windows (manual)

            public static string ResolvePath(string fileName)
            {
                string appData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "P2PSync");
                try { Directory.CreateDirectory(appData); } catch { }
                string newPath = Path.Combine(appData, fileName);
                string oldPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, fileName);
                if (!File.Exists(newPath) && File.Exists(oldPath))
                {
                    try { File.Copy(oldPath, newPath); } catch { }
                }
                return newPath;
            }

            public static Config Load(string path)
            {
                Config c = new Config();
                if (!File.Exists(path)) return c;
                foreach (string line in File.ReadAllLines(path, Encoding.UTF8))
                {
                    int i = line.IndexOf('=');
                    if (i <= 0) continue;
                    string k = line.Substring(0, i).Trim();
                    string v = line.Substring(i + 1).Trim();
                    if (k == "code") c.Code = v;
                    else if (k == "folder") c.Folder = v;
                    else if (k == "share") c.ShareName = v;
                    else if (k == "port") int.TryParse(v, out c.Port);
                    else if (k == "udp_port") int.TryParse(v, out c.UdpPort);
                    else if (k == "server_ip") c.ServerIp = v;
                    else if (k == "local_folder") c.LocalFolder = v;
                    else if (k == "remote_sub") c.RemoteSub = v;
                    else if (k == "drive") c.Drive = v;
                    else if (k == "auto_share") c.AutoShare = v == "1";
                    else if (k == "auto_start") c.AutoStart = v == "1";
                }
                if (c.Port <= 0) c.Port = 7878;
                if (c.UdpPort <= 0) c.UdpPort = 7879;
                if (string.IsNullOrEmpty(c.ShareName)) c.ShareName = "P2PShare";
                return c;
            }

            public void Save(string path)
            {
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("code=" + Code);
                sb.AppendLine("folder=" + Folder);
                sb.AppendLine("share=" + ShareName);
                sb.AppendLine("port=" + Port);
                sb.AppendLine("udp_port=" + UdpPort);
                sb.AppendLine("server_ip=" + ServerIp);
                sb.AppendLine("local_folder=" + LocalFolder);
                sb.AppendLine("remote_sub=" + RemoteSub);
                sb.AppendLine("drive=" + Drive);
                sb.AppendLine("auto_share=" + (AutoShare ? "1" : "0"));
                sb.AppendLine("auto_start=" + (AutoStart ? "1" : "0"));
                File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
            }
        }

        public class ServerForm : Form
        {
            Config Cfg;
            string CfgPath;
            TextBox txtCode, txtFolder, txtClientIp, txtPort;
            CheckBox chkAutoShare, chkAutoStart;
            Button btnPublicar, btnSincronizar, btnModoAuto, btnPause, btnStopServer, btnConsultar, btnFiltro;
            RichTextBox txtPendienteServer, txtPendienteCliente, log;
            ProgressBar progress;
            Label lblStatus, lblLuzConn, lblLuzSync, lblLuzPend;
            Label lblPendienteServer, lblPendienteCliente;
            bool busy, watching, pausado, wantWatch, modoAuto;
            NotifyIcon tray;
            bool reallyExit;
            static bool s_pausado;
            static bool s_clienteVisto;
            static object FileLock = new object();
            static object s_manifestLock = new object();
            static Dictionary<string, ManifestCache> s_manifestCache = new Dictionary<string, ManifestCache>(StringComparer.OrdinalIgnoreCase);
            const int s_manifestTtlSeg = 120;
            class ManifestCache { public List<FileEntry> Entries; public DateTime When; }
            static byte[] buf = new byte[81920];
            ToolTip tip;
            Conn activeClient;
            string activeClientIp = "";
            int activeClientPending = -1;
            readonly object activeClientLock = new object();
            volatile bool pushRequested = false;
            volatile bool pullRequested = false;

            public ServerForm(string[] args)
            {
                CfgPath = Config.ResolvePath("server-config.txt");
                Cfg = Config.Load(CfgPath);
                BuildUi();
                Shown += delegate
                {
                    // No se crean accesos directos/tareas automáticamente.
                    txtFolder.Text = Cfg.Folder;
                    txtClientIp.Text = Cfg.ServerIp;
                    txtPort.Text = Cfg.Port.ToString();
                    chkAutoShare.Checked = Cfg.AutoShare;
                    chkAutoStart.Checked = Cfg.AutoStart;
                    modoAuto = false;
                    btnModoAuto.Text = "Modo Auto: OFF";
                    btnModoAuto.BackColor = Color.FromArgb(120, 60, 60);
                    lblStatus.Text = "Esperando clientes...";
                    SetLuz("cliente", Color.FromArgb(90, 90, 90));
                    SetLuz("sync", Color.FromArgb(90, 90, 90));
                    // AutoStart se controla manualmente desde el checkbox.
                    StartServer();
                };
            }

            Button MakeButton(string text, int x, int y, int w, Color back)
            {
                Button b = new Button();
                b.Text = text;
                b.SetBounds(x, y, w, 28);
                b.FlatStyle = FlatStyle.Flat;
                b.BackColor = back;
                b.ForeColor = Color.White;
                b.FlatAppearance.BorderColor = Color.FromArgb(80, 90, 105);
                return b;
            }

            Label MakeLabel(string text, int x, int y, int w)
            {
                Label l = new Label();
                l.Text = text;
                l.SetBounds(x, y, w, 20);
                l.ForeColor = Color.Silver;
                return l;
            }

            Label MakeLuz(string texto, int x, int y, int w)
            {
                Label l = new Label();
                l.Text = "● " + texto;
                l.SetBounds(x, y, w, 20);
                l.ForeColor = Color.FromArgb(90, 90, 90);
                return l;
            }

            TextBox MakeText(string text, int x, int y, int w)
            {
                TextBox t = new TextBox();
                t.Text = text;
                t.SetBounds(x, y, w, 23);
                t.BackColor = Color.FromArgb(30, 36, 46);
                t.ForeColor = Color.White;
                t.BorderStyle = BorderStyle.FixedSingle;
                return t;
            }

            void AgregarTip(Control c, string texto)
            {
                try
                {
                    if (tip == null) tip = new ToolTip();
                    tip.SetToolTip(c, texto);
                }
                catch { }
            }

            void D(string msg) { P2P.Dbg.W(msg); }

            void SetStatus(string s)
            {
                try
                {
                    if (lblStatus.IsHandleCreated) lblStatus.Invoke((MethodInvoker)delegate { lblStatus.Text = s; });
                }
                catch { }
            }

            void Estado(string texto, Color color)
            {
                try
                {
                    Invoke((MethodInvoker)delegate { lblStatus.Text = texto; lblStatus.ForeColor = color; });
                }
                catch { }
            }

            void SetLuz(string cual, Color color)
            {
                try
                {
                    Invoke((MethodInvoker)delegate
                    {
                        Label l = cual == "conn" ? lblLuzConn : cual == "sync" ? lblLuzSync : lblLuzPend;
                        if (l != null) l.ForeColor = color;
                    });
                }
                catch { }
            }

            void Msg(string text, MessageBoxIcon icon)
            {
                string tag = icon == MessageBoxIcon.Error ? "[ERROR] " : icon == MessageBoxIcon.Warning ? "[AVISO] " : "[OK] ";
                Console.WriteLine();
                Console.WriteLine("   " + tag + text.Replace("\r", "").Replace("\n", "\r\n   "));
                Console.WriteLine();
                try { Invoke((MethodInvoker)delegate { log.AppendText("   " + tag + text.Replace("\r", "").Replace("\n", "\r\n   ") + "\r\n"); log.SelectionStart = log.TextLength; log.ScrollToCaret(); }); } catch { }
            }

            void AppendPendiente(RichTextBox box, string texto, Color color)
            {
                try
                {
                    if (box.IsHandleCreated)
                    {
                        box.Invoke((MethodInvoker)delegate
                        {
                            box.SelectionStart = box.TextLength;
                            box.SelectionColor = color;
                            box.AppendText(texto + "\r\n");
                            box.SelectionStart = box.TextLength;
                            box.ScrollToCaret();
                        });
                    }
                }
                catch { }
            }

            void LimpiarPendiente(RichTextBox box)
            {
                try
                {
                    if (box.IsHandleCreated)
                    {
                        box.Invoke((MethodInvoker)delegate { box.Clear(); });
                    }
                }
                catch { }
            }

            void BuildUi()
            {
                Text = "P2PSync · Servidor";
                Width = 940;
                Height = 700;
                FormBorderStyle = FormBorderStyle.Sizable;
                MaximizeBox = true;
                MinimumSize = new Size(820, 620);
                StartPosition = FormStartPosition.CenterScreen;
                BackColor = Color.FromArgb(18, 22, 30);
                ForeColor = Color.White;
                Font = new Font("Segoe UI", 9f);

                Label title = new Label();
                title.Text = "P2PSync · Servidor";
                title.Font = new Font("Segoe UI", 13f, FontStyle.Bold);
                title.ForeColor = Color.FromArgb(120, 220, 140);
                title.SetBounds(15, 10, 300, 28);
                Controls.Add(title);

                Controls.Add(MakeLabel("Carpeta raíz (servidor):", 15, 46, 140));
                txtFolder = MakeText(Cfg.Folder, 155, 44, 360);
                Controls.Add(txtFolder);
                AgregarTip(txtFolder, "Carpeta raíz del servidor. Aquí recibe publicaciones del cliente y desde aquí se publican cambios al cliente.");

                Button btnExaminar = MakeButton("Examinar...", 520, 44, 100, Color.FromArgb(80, 80, 80));
                btnExaminar.Click += delegate
                {
                    FolderBrowserDialog dlg = new FolderBrowserDialog();
                    dlg.SelectedPath = txtFolder.Text;
                    if (dlg.ShowDialog() == DialogResult.OK)
                    {
                        txtFolder.Text = dlg.SelectedPath;
                        SaveConfig();
                    }
                };
                Controls.Add(btnExaminar);

                Controls.Add(MakeLabel("Clave:", 15, 76, 50));
                txtCode = MakeText(Cfg.Code, 155, 74, 160);
                Controls.Add(txtCode);
                AgregarTip(txtCode, "Clave que deben usar cliente y servidor para vincularse.");

                Controls.Add(MakeLabel("IP cliente permitida:", 330, 76, 120));
                txtClientIp = MakeText(Cfg.ServerIp, 450, 74, 140);
                Controls.Add(txtClientIp);
                AgregarTip(txtClientIp, "IP del CLI permitida para más seguridad (opcional). También se usa para publicar/sincronizar hacia el cliente.");

                Controls.Add(MakeLabel("Puerto (auto):", 605, 76, 80));
                txtPort = MakeText(Cfg.Port.ToString(), 685, 74, 70);
                Controls.Add(txtPort);
                AgregarTip(txtPort, "Puerto TCP (por defecto 7878). Se puede cambiar si hay conflicto.");

                chkAutoShare = new CheckBox();
                chkAutoShare.Text = "Compartir automáticamente";
                chkAutoShare.SetBounds(770, 76, 150, 22);
                chkAutoShare.ForeColor = Color.White;
                chkAutoShare.Checked = Cfg.AutoShare;
                chkAutoShare.CheckedChanged += delegate { Cfg.AutoShare = chkAutoShare.Checked; SaveConfig(); };
                Controls.Add(chkAutoShare);

                btnPublicar = MakeButton("Publicar → Cliente", 15, 110, 150, Color.FromArgb(60, 160, 60));
                btnPublicar.Click += delegate { Publicar(); };
                Controls.Add(btnPublicar);
                AgregarTip(btnPublicar, "Publica al cliente los cambios pendientes del servidor (carpeta raíz).");

                btnSincronizar = MakeButton("Sincronizar ← Cliente", 175, 110, 160, Color.FromArgb(60, 120, 200));
                btnSincronizar.Click += delegate { Sincronizar(); };
                Controls.Add(btnSincronizar);
                AgregarTip(btnSincronizar, "Trae al servidor los cambios pendientes del cliente (su copia local) a la carpeta raíz.");

                btnModoAuto = MakeButton("Modo Auto: OFF", 345, 110, 150, Color.FromArgb(120, 60, 60));
                btnModoAuto.Click += delegate { ToggleModoAuto(); };
                Controls.Add(btnModoAuto);
                AgregarTip(btnModoAuto, "Modo automático (DESACTIVADO por defecto).");

                btnPause = MakeButton("Pausar", 505, 110, 90, Color.FromArgb(160, 100, 40));
                btnPause.Click += delegate { pausado = !pausado; btnPause.Text = pausado ? "Reanudar" : "Pausar"; SetStatus(pausado ? "PAUSADO" : "Reanudado"); };
                Controls.Add(btnPause);

                btnStopServer = MakeButton("Detener servidor", 605, 110, 120, Color.FromArgb(160, 60, 60));
                btnStopServer.Click += delegate { reallyExit = true; Close(); };
                Controls.Add(btnStopServer);

                btnConsultar = MakeButton("Consultar cambios", 740, 44, 140, Color.FromArgb(70, 110, 160));
                btnConsultar.Click += delegate { ConsultarCambios(); };
                Controls.Add(btnConsultar);
                AgregarTip(btnConsultar, "Actualiza pendientes (S11/S12) y estado con el cliente conectado");

                btnFiltro = MakeButton("Carpetas (filtro)", 15, 145, 130, Color.FromArgb(90, 90, 120));
                btnFiltro.Click += delegate { AbrirDialogoFiltro(); };
                Controls.Add(btnFiltro);
                AgregarTip(btnFiltro, "Seleccionar qué carpetas incluir/excluir de la sincronización");

                chkAutoStart = new CheckBox();
                chkAutoStart.Text = "Iniciar con Windows";
                chkAutoStart.SetBounds(740, 112, 150, 22);
                chkAutoStart.ForeColor = Color.White;
                chkAutoStart.Checked = Cfg.AutoStart;
                chkAutoStart.CheckedChanged += delegate { Cfg.AutoStart = chkAutoStart.Checked; SaveConfig(); ApplyAutoStart(); };
                Controls.Add(chkAutoStart);

                lblPendienteServer = new Label();
                lblPendienteServer.Text = "Pendientes SERVIDOR → CLIENTE (sin publicar)";
                lblPendienteServer.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
                lblPendienteServer.ForeColor = Color.FromArgb(60, 160, 60);
                lblPendienteServer.SetBounds(15, 150, 430, 20);
                Controls.Add(lblPendienteServer);

                txtPendienteServer = new RichTextBox();
                txtPendienteServer.ReadOnly = true;
                txtPendienteServer.BackColor = Color.FromArgb(10, 12, 16);
                txtPendienteServer.ForeColor = Color.FromArgb(120, 220, 140);
                txtPendienteServer.Font = new Font("Consolas", 8.5f);
                txtPendienteServer.SetBounds(15, 173, 440, 150);
                txtPendienteServer.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
                Controls.Add(txtPendienteServer);

                lblPendienteCliente = new Label();
                lblPendienteCliente.Text = "Pendientes CLIENTE → SERVIDOR (sin publicar)";
                lblPendienteCliente.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
                lblPendienteCliente.ForeColor = Color.FromArgb(255, 200, 90);
                lblPendienteCliente.SetBounds(465, 150, 430, 20);
                lblPendienteCliente.Anchor = AnchorStyles.Top | AnchorStyles.Right;
                Controls.Add(lblPendienteCliente);

                txtPendienteCliente = new RichTextBox();
                txtPendienteCliente.ReadOnly = true;
                txtPendienteCliente.BackColor = Color.FromArgb(10, 12, 16);
                txtPendienteCliente.ForeColor = Color.FromArgb(255, 220, 120);
                txtPendienteCliente.Font = new Font("Consolas", 8.5f);
                txtPendienteCliente.SetBounds(465, 173, 440, 150);
                txtPendienteCliente.Anchor = AnchorStyles.Top | AnchorStyles.Right;
                Controls.Add(txtPendienteCliente);

                lblStatus = new Label();
                lblStatus.Text = "Esperando clientes...";
                lblStatus.ForeColor = Color.FromArgb(120, 220, 140);
                lblStatus.SetBounds(15, 330, 700, 20);
                lblStatus.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
                Controls.Add(lblStatus);

                lblLuzConn = MakeLuz("Conexión", 15, 355, 100);
                Controls.Add(lblLuzConn);
                lblLuzSync = MakeLuz("Sincronizando", 130, 355, 120);
                Controls.Add(lblLuzSync);
                lblLuzPend = MakeLuz("Pendientes", 270, 355, 120);
                Controls.Add(lblLuzPend);

                progress = new ProgressBar();
                progress.SetBounds(15, 332, 400, 10);
                progress.Visible = false;
                progress.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
                Controls.Add(progress);

                log = new RichTextBox();
                log.ReadOnly = true;
                log.ScrollBars = RichTextBoxScrollBars.Both;
                log.WordWrap = false;
                log.BackColor = Color.FromArgb(8, 10, 14);
                log.ForeColor = Color.FromArgb(200, 210, 220);
                log.Font = new Font("Consolas", 8.5f);
                log.SetBounds(15, 380, 895, 260);
                log.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
                Controls.Add(log);

                // Ajusta la ventana al área de trabajo (escala si la pantalla es pequeña)
                UiFit.Fit(this, 940, 700, 820, 620);

                SetupTray();
                FormClosing += delegate(object s, FormClosingEventArgs e)
                {
                    SaveConfig();
                    if (!reallyExit && e.CloseReason == CloseReason.UserClosing)
                    {
                        e.Cancel = true;
                        HideToTray();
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
                tray.Text = "P2PSync - Servidor";
                tray.Visible = true;
                ContextMenuStrip menu = new ContextMenuStrip();
                menu.Items.Add("Abrir ventana", null, delegate { Show(); WindowState = FormWindowState.Normal; Activate(); });
                menu.Items.Add("Salir", null, delegate { reallyExit = true; watching = false; Close(); });
                tray.ContextMenuStrip = menu;
                tray.DoubleClick += delegate { Show(); WindowState = FormWindowState.Normal; Activate(); };
            }

            void HideToTray()
            {
                Hide();
                try
                {
                    tray.BalloonTipTitle = "P2PSync Servidor";
                    tray.BalloonTipText = "Sigue funcionando en segundo plano.";
                    tray.BalloonTipIcon = ToolTipIcon.Info;
                    tray.Visible = true;
                    tray.ShowBalloonTip(3000);
                }
                catch { }
            }

            void StartServer()
            {
                Thread t = new Thread(delegate()
                {
                    try
                    {
                        TcpListener listener = new TcpListener(IPAddress.Any, Cfg.Port);
                        listener.Start();
                        SetStatus("Servidor escuchando en puerto " + Cfg.Port + "...");
                        Log("Servidor iniciado en puerto " + Cfg.Port);
                        while (reallyExit == false)
                        {
                            try
                            {
                                TcpClient client = listener.AcceptTcpClient();
                                Thread ct = new Thread(delegate() { AtenderCliente(client); });
                                ct.IsBackground = true;
                                ct.Start();
                            }
                            catch { break; }
                        }
                        listener.Stop();
                    }
                    catch (Exception ex)
                    {
                        SetStatus("Error servidor: " + ex.Message);
                        Log("Error servidor: " + ex.Message);
                    }
                });
                t.IsBackground = true;
                t.Start();
            }

            void AtenderCliente(TcpClient client)
            {
                Conn c = new Conn(client);
                try
                {
                    string remoteIp = "";
                    try { remoteIp = ((IPEndPoint)client.Client.RemoteEndPoint).Address.ToString(); } catch { remoteIp = ""; }
                    if (!string.IsNullOrEmpty(Cfg.ServerIp) && !string.IsNullOrEmpty(remoteIp) && Cfg.ServerIp.Trim() != remoteIp)
                    {
                        Log("Conexión rechazada por IP no permitida: " + remoteIp);
                        c.WriteLine("DENIED");
                        c.Dispose();
                        return;
                    }
                    c.WriteLine("AUTH " + Cfg.Code);
                    string resp = c.ReadLine();
                    if (resp == null || !resp.StartsWith("OK"))
                    {
                        c.WriteLine("DENIED");
                        c.Dispose();
                        return;
                    }
                    c.WriteLine("OK|share=" + Cfg.ShareName + "|host=" + Environment.MachineName);
                    Log("Cliente autenticado" + (remoteIp == "" ? "" : " (" + remoteIp + ")"));
                    SetLuz("cliente", Color.FromArgb(120, 220, 140));
                    s_clienteVisto = true;
                    lock (activeClientLock) { activeClient = c; activeClientIp = remoteIp; }

                    while (reallyExit == false)
                    {
                        string cmd = c.ReadLine();
                        if (cmd == null || cmd == "BYE") break;
                        if (cmd == "PING") { lock (activeClientLock) { c.WriteLine("PONG"); } continue; }
                        if (cmd.StartsWith("STATUS|"))
                        {
                            // STATUS|<pendingLocalCount>
                            string sCount = cmd.Substring(7).Trim();
                            int n; if (int.TryParse(sCount, out n)) activeClientPending = n; else activeClientPending = -1;
                            if (pushRequested)
                            {
                                pushRequested = false;
                                PushToClientOnSession(c);
                            }
                            else
                            {
                                lock (activeClientLock) { c.WriteLine("OK|STATUS"); }
                            }
                            try { Invoke((MethodInvoker)delegate { ActualizarPantallas(Cfg.Folder); }); } catch { }
                            continue;
                        }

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
                            EnviarManifest(c, cmd.Substring(9));
                            SetLuz("sync", Color.FromArgb(90, 90, 90));
                        }
                        else if (cmd.StartsWith("GET|"))
                        {
                            string rel = cmd.Substring(4);
                            string full = Util.SafeJoin(Cfg.Folder, rel);
                            if (File.Exists(full))
                            {
                                FileEntry fe = new FileEntry { Rel = rel, Size = new FileInfo(full).Length, Hash = P2P.Util.Sha256File(full) };
                                c.WriteLine("F|" + fe.ToLine());
                                using (FileStream fs = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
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
                                c.ReadLine();
                            }
                            else c.WriteLine("ERR|no existe");
                        }
                        else if (cmd.StartsWith("F|"))
                        {
                            string rel = cmd.Substring(2);
                            FileEntry e = FileEntry.FromLine(rel);
                            string dest = Util.SafeJoin(Cfg.Folder, rel);
                            string padre = Path.GetDirectoryName(dest);
                            if (!string.IsNullOrEmpty(padre)) Directory.CreateDirectory(padre);
                            string tmp = dest + ".part-" + Guid.NewGuid().ToString("N");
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
                            if (P2P.Util.Sha256File(tmp) == e.Hash)
                            {
                                if (File.Exists(dest)) File.Delete(dest);
                                File.Move(tmp, dest);
                                c.WriteLine("OK");
                                Log("Recibido: " + rel);
                            }
                            else
                            {
                                File.Delete(tmp);
                                c.WriteLine("FAIL|" + rel + "|hash");
                                Log("Hash inválido: " + rel);
                            }
                        }
                        else if (cmd.StartsWith("DEL|"))
                        {
                            string rel = cmd.Substring(4);
                            string full = Util.SafeJoin(Cfg.Folder, rel);
                            if (File.Exists(full)) File.Delete(full);
                            c.WriteLine("OK");
                            Log("Eliminado en servidor: " + rel);
                        }
                    }
                }
                catch (System.IO.IOException) { Log("Cliente desconectado."); }
                catch (Exception ex) { Log("Error cliente: " + ex.Message); }
                finally
                {
                    lock (activeClientLock) { if (activeClient == c) { activeClient = null; activeClientIp = ""; activeClientPending = -1; } }
                    try { c.Dispose(); } catch { }
                    SetLuz("cliente", Color.FromArgb(90, 90, 90));
                    try { Invoke((MethodInvoker)delegate { ActualizarPantallas(Cfg.Folder); }); } catch { }
                }
            }

            void EnviarManifest(Conn c, string relPath)
            {
                string key = relPath ?? "";
                List<FileEntry> entries = null;
                bool desdeCache = false;
                lock (s_manifestLock)
                {
                    ManifestCache hit;
                    if (s_manifestCache.TryGetValue(key, out hit) && (DateTime.Now - hit.When).TotalSeconds < s_manifestTtlSeg)
                    {
                        entries = hit.Entries;
                        desdeCache = true;
                    }
                }
                if (entries == null)
                {
                    entries = new List<FileEntry>();
                    string dir = Util.SafeJoin(Cfg.Folder, relPath);
                    int[] contador = new int[1];
                    DateTime inicio = DateTime.Now;
                    Util.WalkStream(dir, delegate(FileEntry e)
                    {
                        entries.Add(e);
                        contador[0]++;
                        if (contador[0] % 2000 == 0)
                            Log("  Manifest: " + contador[0] + " archivos (" + ((int)(DateTime.Now - inicio).TotalSeconds) + " s)...");
                    });
                    lock (s_manifestLock)
                        s_manifestCache[key] = new ManifestCache { Entries = entries, When = DateTime.Now };
                    Log("  Manifest construido: " + entries.Count + " archivos en " + ((int)(DateTime.Now - inicio).TotalSeconds) + " s");
                }
                if (desdeCache) Log("  Manifest desde cache: " + entries.Count + " archivos");
                foreach (FileEntry e in entries) c.WriteLine("M|" + e.ToLine());
                c.WriteLine("END");
            }

            void InvalidarCacheManifest()
            {
                lock (s_manifestLock) s_manifestCache.Clear();
            }

            void PushToClientOnSession(Conn c)
            {
                try
                {
                    string serverFolder = Cfg.Folder;
                    if (string.IsNullOrEmpty(serverFolder) || !Directory.Exists(serverFolder)) { lock (activeClientLock) { c.WriteLine("OK|STATUS"); } return; }
                    List<FileEntry> pendientes = CalcularPendientesServer(serverFolder);
                    if (pendientes == null || pendientes.Count == 0)
                    {
                        lock (activeClientLock) { c.WriteLine("OK|NOPENDING"); }
                        return;
                    }
                    lock (activeClientLock) { c.WriteLine("PUSH_START|" + pendientes.Count); }
                    int done = 0;
                    foreach (FileEntry e in pendientes)
                    {
                        SetProgress(done, pendientes.Count, "Publicando " + e.Rel);
                        EnviarArchivoServidor(c, e, serverFolder);
                        done++;
                        SetProgress(done, pendientes.Count, "Publicado " + e.Rel);
                    }
                    lock (activeClientLock) { c.WriteLine("PUSH_END"); }
                    GuardarEstadoServidor(publicar: true, local: serverFolder);
                    ActualizarPantallas(serverFolder);
                    SetStatus("Publicado al cliente: " + pendientes.Count + " archivo(s)");
                }
                catch (Exception ex)
                {
                    try { Log("Error push: " + ex.Message); } catch { }
                    try { lock (activeClientLock) { c.WriteLine("ERR|" + ex.Message); } } catch { }
                }
            }

            void Publicar()
            {
                if (busy) return;
                SaveConfig();
                string serverFolder = Cfg.Folder;
                if (!Directory.Exists(serverFolder)) { Msg("La carpeta del servidor no existe.\n" + serverFolder, MessageBoxIcon.Warning); return; }
                ActualizarPantallas(serverFolder);

                lock (activeClientLock)
                {
                    if (activeClient != null)
                    {
                        pushRequested = true;
                        SetStatus("Publicación solicitada: se enviará en la próxima consulta del cliente...");
                        Log("Publicación en cola (sesión activa con " + activeClientIp + ")");
                        return;
                    }
                }

                SetBusy(true);
                SetStatus("Publicando cambios del servidor al cliente...");
                Thread t = new Thread(delegate()
                {
                    try
                    {
                        List<FileEntry> pendientes = CalcularPendientesServer(serverFolder);
                        D("Publicar (servidor→cliente): pendientes = " + pendientes.Count);
                        if (pendientes.Count == 0)
                        {
                            SetStatus("No hay cambios pendientes para publicar.");
                            Msg("No hay cambios pendientes para publicar.", MessageBoxIcon.Information);
                            return;
                        }

                        int done = 0;
                        using (Conn c = ConectarCliente())
                        {
                            foreach (FileEntry e in pendientes)
                            {
                                SetProgress(done, pendientes.Count, "Publicando " + e.Rel);
                                EnviarArchivoServidor(c, e, serverFolder);
                                done++;
                                SetProgress(done, pendientes.Count, "Publicado " + e.Rel);
                            }
                            c.WriteLine("BYE");
                        }
                        GuardarEstadoServidor(publicar: true, local: serverFolder);
                        ActualizarPantallas(serverFolder);
                        SetStatus("Publicado: " + pendientes.Count + " archivo(s)");
                        Msg("Publicado: " + pendientes.Count + " archivo(s) al cliente.", MessageBoxIcon.Information);
                    }
                    catch (Exception ex)
                    {
                        SetStatus("Error al publicar: " + ex.Message);
                        Msg("Error al publicar:\n" + ex.Message, MessageBoxIcon.Error);
                    }
                    finally { SetBusy(false); }
                });
                t.IsBackground = true;
                t.Start();
            }

            void Sincronizar()
            {
                if (busy) return;
                SaveConfig();
                string serverFolder = Cfg.Folder;
                if (!Directory.Exists(serverFolder)) { Msg("La carpeta del servidor no existe.\n" + serverFolder, MessageBoxIcon.Warning); return; }

                SetBusy(true);
                SetStatus("Sincronizando desde cliente...");
                Thread t = new Thread(delegate()
                {
                    try
                    {
                        using (Conn c = ConectarCliente())
                        {
                            c.WriteLine("MANIFEST ");
                            Dictionary<string, FileEntry> cliente = new Dictionary<string, FileEntry>(StringComparer.OrdinalIgnoreCase);
                            string linea = c.ReadLine();
                            while (linea != null && linea != "END")
                            {
                                if (linea.StartsWith("M|"))
                                {
                                    FileEntry e = FileEntry.FromLine(linea.Substring(2));
                                    if (e != null) cliente[e.Rel] = e;
                                }
                                linea = c.ReadLine();
                            }

                            Dictionary<string, string> estadoServidor = CargarEstadoServidor(serverFolder);
                            List<FileEntry> paraBajar = new List<FileEntry>();
                            foreach (var kv in cliente)
                            {
                                string rel = kv.Key;
                                FileEntry fe = kv.Value;
                                string hashServidor;
                                if (!estadoServidor.TryGetValue(rel, out hashServidor) || hashServidor != fe.Hash)
                                {
                                    paraBajar.Add(fe);
                                }
                            }

                            foreach (var kv in estadoServidor)
                            {
                                string rel = kv.Key;
                                if (!cliente.ContainsKey(rel))
                                {
                                    string full = Path.Combine(serverFolder, rel);
                                    if (File.Exists(full)) File.Delete(full);
                                    estadoServidor.Remove(rel);
                                }
                            }

                            int bajados = 0;
                            foreach (FileEntry fe in paraBajar)
                            {
                                string full = Path.Combine(serverFolder, fe.Rel);
                                string padre = Path.GetDirectoryName(full);
                                if (!string.IsNullOrEmpty(padre)) Directory.CreateDirectory(padre);

                                bool sobrescribir = true;
                                string hashPublicado;
                                if (File.Exists(full) && estadoServidor.TryGetValue(fe.Rel, out hashPublicado))
                                {
                                    string hashActual = P2P.Util.Sha256File(full);
                                    if (hashActual != hashPublicado)
                                    {
                                        DateTime fechaLocal = File.GetLastWriteTimeUtc(full);
                                        DateTime fechaCliente = DateTime.UtcNow;
                                        if (fechaLocal > fechaCliente) sobrescribir = false;
                                    }
                                }

                                if (sobrescribir)
                                {
                                    c.WriteLine("GET|" + fe.Rel);
                                    string resp = c.ReadLine();
                                    if (resp == null || !resp.StartsWith("F|")) continue;
                                    FileEntry fe2 = FileEntry.FromLine(resp.Substring(2));
                                    string tmp = full + ".part-" + Guid.NewGuid().ToString("N");
                                    using (FileStream fs = new FileStream(tmp, FileMode.Create, FileAccess.Write))
                                    {
                                        long left = fe2.Size;
                                        while (left > 0)
                                        {
                                            int chunk = (int)Math.Min(buf.Length, left);
                                            c.ReadExact(buf, chunk);
                                            fs.Write(buf, 0, chunk);
                                            left -= chunk;
                                        }
                                    }
                                    if (P2P.Util.Sha256File(tmp) == fe2.Hash)
                                    {
                                        if (File.Exists(full)) File.Delete(full);
                                        File.Move(tmp, full);
                                        bajados++;
                                    }
                                    else File.Delete(tmp);
                                }
                                c.WriteLine("OK");
                            }
                            c.WriteLine("BYE");
                        }

                        GuardarEstadoServidor(publicar: false, local: serverFolder);
                        ActualizarPantallas(serverFolder);
                        SetStatus("Sincronizado desde el cliente");
                        Msg("Sincronizado: cambios traídos del cliente.", MessageBoxIcon.Information);
                    }
                    catch (Exception ex)
                    {
                        SetStatus("Error al sincronizar: " + ex.Message);
                        Msg("Error al sincronizar:\n" + ex.Message, MessageBoxIcon.Error);
                    }
                    finally { SetBusy(false); }
                });
                t.IsBackground = true;
                t.Start();
            }

            void FusionarAutomatico()
            {
                if (busy) return;
                SetBusy(true);
                Thread t = new Thread(delegate()
                {
                    try
                    {
                        string serverFolder = Cfg.Folder;
                        if (!Directory.Exists(serverFolder)) return;

                        List<FileEntry> pendientesServer = CalcularPendientesServer(serverFolder);
                        D("Fusión servidor: pendientes = " + pendientesServer.Count);

                        if (pendientesServer.Count > 0)
                        {
                            using (Conn c = ConectarCliente())
                            {
                                foreach (FileEntry e in pendientesServer)
                                {
                                    EnviarArchivoServidor(c, e, serverFolder);
                                }
                                c.WriteLine("BYE");
                            }
                            GuardarEstadoServidor(publicar: true, local: serverFolder);
                        }

                        using (Conn c = ConectarCliente())
                        {
                            c.WriteLine("MANIFEST ");
                            Dictionary<string, FileEntry> cliente = new Dictionary<string, FileEntry>(StringComparer.OrdinalIgnoreCase);
                            string linea = c.ReadLine();
                            while (linea != null && linea != "END")
                            {
                                if (linea.StartsWith("M|"))
                                {
                                    FileEntry e = FileEntry.FromLine(linea.Substring(2));
                                    if (e != null) cliente[e.Rel] = e;
                                }
                                linea = c.ReadLine();
                            }

                            Dictionary<string, string> estadoServidor = CargarEstadoServidor(serverFolder);
                            List<FileEntry> paraBajar = new List<FileEntry>();
                            foreach (var kv in cliente)
                            {
                                string rel = kv.Key;
                                FileEntry fe = kv.Value;
                                string hashServidor;
                                if (!estadoServidor.TryGetValue(rel, out hashServidor) || hashServidor != fe.Hash)
                                {
                                    paraBajar.Add(fe);
                                }
                            }

                            foreach (var kv in estadoServidor)
                            {
                                string rel = kv.Key;
                                if (!cliente.ContainsKey(rel))
                                {
                                    string full = Path.Combine(serverFolder, rel);
                                    if (File.Exists(full)) File.Delete(full);
                                    estadoServidor.Remove(rel);
                                }
                            }

                            foreach (FileEntry fe in paraBajar)
                            {
                                string full = Path.Combine(serverFolder, fe.Rel);
                                string padre = Path.GetDirectoryName(full);
                                if (!string.IsNullOrEmpty(padre)) Directory.CreateDirectory(padre);

                                bool sobrescribir = true;
                                string hashPublicado;
                                if (File.Exists(full) && estadoServidor.TryGetValue(fe.Rel, out hashPublicado))
                                {
                                    string hashActual = P2P.Util.Sha256File(full);
                                    if (hashActual != hashPublicado)
                                    {
                                        DateTime fechaLocal = File.GetLastWriteTimeUtc(full);
                                        DateTime fechaCliente = DateTime.UtcNow;
                                        if (fechaLocal > fechaCliente) sobrescribir = false;
                                    }
                                }

                                if (sobrescribir)
                                {
                                    c.WriteLine("GET|" + fe.Rel);
                                    string resp = c.ReadLine();
                                    if (resp == null || !resp.StartsWith("F|")) continue;
                                    FileEntry fe2 = FileEntry.FromLine(resp.Substring(2));
                                    string tmp = full + ".part-" + Guid.NewGuid().ToString("N");
                                    using (FileStream fs = new FileStream(tmp, FileMode.Create, FileAccess.Write))
                                    {
                                        long left = fe2.Size;
                                        while (left > 0)
                                        {
                                            int chunk = (int)Math.Min(buf.Length, left);
                                            c.ReadExact(buf, chunk);
                                            fs.Write(buf, 0, chunk);
                                            left -= chunk;
                                        }
                                    }
                                    if (P2P.Util.Sha256File(tmp) == fe2.Hash)
                                    {
                                        if (File.Exists(full)) File.Delete(full);
                                        File.Move(tmp, full);
                                    }
                                    else File.Delete(tmp);
                                }
                                c.WriteLine("OK");
                            }
                            c.WriteLine("BYE");
                        }

                        GuardarEstadoServidor(publicar: false, local: serverFolder);
                        ActualizarPantallas(serverFolder);
                    }
                    catch (Exception ex)
                    {
                        SetStatus("Error fusión servidor: " + ex.Message);
                        D("Fusión servidor error: " + ex.Message);
                    }
                    finally { SetBusy(false); }
                });
                t.IsBackground = true;
                t.Start();
            }

            Conn ConectarCliente()
            {
                if (string.IsNullOrEmpty(Cfg.ServerIp)) throw new Exception("Falta la IP del cliente (configúrala en el servidor)");
                if (string.IsNullOrEmpty(Cfg.Code)) throw new Exception("Falta la clave");
                TcpClient tcp = new TcpClient();
                IAsyncResult ar = tcp.BeginConnect(Cfg.ServerIp, Cfg.Port, null, null);
                if (!ar.AsyncWaitHandle.WaitOne(8000))
                {
                    tcp.Close();
                    throw new Exception("Tiempo de espera agotado conectando al cliente " + Cfg.ServerIp + ":" + Cfg.Port);
                }
                tcp.EndConnect(ar);
                Conn c = new Conn(tcp);
                string saludo = c.ReadLine();
                if (saludo == null || !saludo.StartsWith("AUTH "))
                {
                    c.Dispose();
                    throw new Exception("El cliente rechazó la clave");
                }
                string codigoCliente = saludo.Substring(5).Trim();
                if (!string.Equals(codigoCliente, Cfg.Code.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    c.Dispose();
                    throw new Exception("La clave no coincide con la del cliente");
                }
                c.WriteLine("OK");
                string resp = c.ReadLine();
                if (resp == null || !resp.StartsWith("OK"))
                {
                    c.Dispose();
                    throw new Exception("El cliente rechazó la clave");
                }
                return c;
            }

            void EnviarArchivoServidor(Conn c, FileEntry e, string serverFolder)
            {
                string full = Path.Combine(serverFolder, e.Rel);
                string padre = Path.GetDirectoryName(full);
                if (!string.IsNullOrEmpty(padre)) Directory.CreateDirectory(padre);
                c.WriteLine("F|" + e.ToLine());
                using (FileStream fs = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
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
                string resp = c.ReadLine();
            }

            List<FileEntry> CalcularPendientesServer(string serverFolder)
            {
                List<FileEntry> resultado = new List<FileEntry>();
                if (!Directory.Exists(serverFolder)) return resultado;
                Dictionary<string, string> estado = CargarEstadoServidor(serverFolder);
                P2P.Util.Ignore.Load(serverFolder);
                List<FileEntry> actual = P2P.Util.BuildManifest(serverFolder);
                P2P.FolderFilter filtro = new P2P.FolderFilter();
                filtro.Load(serverFolder);
                actual = filtro.Apply(actual);
                foreach (FileEntry e in actual)
                {
                    string hashGuardado;
                    if (!estado.TryGetValue(e.Rel, out hashGuardado) || hashGuardado != e.Hash)
                        resultado.Add(e);
                }
                foreach (var kv in estado)
                {
                    string full = Path.Combine(serverFolder, kv.Key);
                    if (!File.Exists(full))
                        resultado.Add(new FileEntry { Rel = kv.Key, Size = 0, Hash = "DELETED" });
                }
                return resultado;
            }

            Dictionary<string, string> CargarEstadoServidor(string local)
            {
                Dictionary<string, string> estado = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                string path = Path.Combine(local, ".p2pstate");
                if (!File.Exists(path)) return estado;
                foreach (string linea in File.ReadAllLines(path, Encoding.UTF8))
                {
                    int i = linea.LastIndexOf('|');
                    if (i <= 0) continue;
                    estado[linea.Substring(0, i)] = linea.Substring(i + 1);
                }
                return estado;
            }

            void GuardarEstadoServidor(bool publicar, string local)
            {
                if (!Directory.Exists(local)) return;
                List<FileEntry> actual = P2P.Util.BuildManifest(local);
                StringBuilder sb = new StringBuilder();
                List<string> keys = new List<string>();
                foreach (FileEntry e in actual) keys.Add(e.Rel);
                keys.Sort(StringComparer.OrdinalIgnoreCase);
                foreach (string k in keys)
                {
                    FileEntry e = null;
                    foreach (FileEntry ae in actual)
                        if (ae.Rel == k) { e = ae; break; }
                    if (e != null) sb.AppendLine(k + "|" + e.Hash);
                }
                File.WriteAllText(Path.Combine(local, ".p2pstate"), sb.ToString(), new UTF8Encoding(false));
            }

            void AbrirDialogoFiltro()
            {
                string serverFolder = txtFolder.Text.Trim();
                if (!Directory.Exists(serverFolder)) { Msg("La carpeta del servidor no existe.\n" + serverFolder, MessageBoxIcon.Warning); return; }
                try
                {
                    List<string> dirs = new List<string>();
                    foreach (string d in Directory.GetDirectories(serverFolder))
                    {
                        string name = Path.GetFileName(d);
                        if (P2P.Util.Ignore.IsIgnoredDir(name)) continue;
                        dirs.Add(name);
                    }
                    dirs.Sort(StringComparer.OrdinalIgnoreCase);

                    // Cargar filtro actual
                    string filterPath = Path.Combine(serverFolder, ".p2psync-filters.txt");
                    HashSet<string> currentInclude = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    bool only = false;
                    if (File.Exists(filterPath))
                    {
                        foreach (string line in File.ReadAllLines(filterPath))
                        {
                            string t = line.Trim();
                            if (t == "" || t.StartsWith("#") || t.StartsWith("//")) continue;
                            int i = t.IndexOf('=');
                            if (i <= 0) continue;
                            string k = t.Substring(0, i).Trim().ToLower();
                            string v = t.Substring(i + 1).Trim();
                            if (k == "include") currentInclude.Add(v);
                            else if (k == "mode") only = v.ToLower() == "only";
                        }
                    }

                    using (Form dlg = new Form())
                    using (CheckedListBox clb = new CheckedListBox())
                    using (Button btnOk = new Button())
                    using (RadioButton rbAll = new RadioButton())
                    using (RadioButton rbOnly = new RadioButton())
                    {
                        dlg.Text = "Filtro de carpetas - " + serverFolder;
                        dlg.Size = new Size(400, 500);
                        dlg.StartPosition = FormStartPosition.CenterParent;
                        dlg.BackColor = Color.FromArgb(18, 22, 30);
                        dlg.ForeColor = Color.White;
                        dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
                        dlg.MaximizeBox = false;
                        dlg.MinimizeBox = false;

                        Label lblInfo = new Label();
                        lblInfo.Text = "Marca las carpetas que se sincronizarán:";
                        lblInfo.SetBounds(10, 10, 380, 20);
                        dlg.Controls.Add(lblInfo);

                        rbAll.Text = "Sincronizar todas las carpetas";
                        rbAll.SetBounds(10, 35, 200, 20);
                        rbAll.Checked = currentInclude.Count == 0;
                        rbAll.CheckedChanged += delegate { clb.Enabled = !rbAll.Checked; };
                        dlg.Controls.Add(rbAll);

                        rbOnly.Text = "Solo las marcadas";
                        rbOnly.SetBounds(220, 35, 160, 20);
                        rbOnly.Checked = currentInclude.Count > 0 && only;
                        rbOnly.CheckedChanged += delegate { if (rbOnly.Checked) rbAll.Checked = false; };
                        dlg.Controls.Add(rbOnly);

                        clb.CheckOnClick = true;
                        clb.SetBounds(10, 65, 380, 350);
                        clb.BackColor = Color.FromArgb(10, 12, 16);
                        clb.ForeColor = Color.White;
                        foreach (string d in dirs)
                        {
                            int idx = clb.Items.Add(d, currentInclude.Contains(d));
                        }
                        dlg.Controls.Add(clb);

                        btnOk.Text = "Guardar";
                        btnOk.SetBounds(10, 425, 100, 30);
                        btnOk.BackColor = Color.FromArgb(60, 160, 60);
                        btnOk.ForeColor = Color.White;
                        btnOk.FlatStyle = FlatStyle.Flat;
                        btnOk.Click += delegate
                        {
                            List<string> selected = new List<string>();
                            if (!rbAll.Checked)
                            {
                                foreach (string item in clb.CheckedItems)
                                    selected.Add(item.ToString());
                            }
                            // Guardar archivo
                            using (System.IO.StreamWriter w = new System.IO.StreamWriter(filterPath, false, System.Text.Encoding.UTF8))
                            {
                                w.WriteLine("# Filtro de carpetas P2PSync");
                                w.WriteLine("# Generado por la UI");
                                if (rbAll.Checked)
                                {
                                    w.WriteLine("# (todas las carpetas)");
                                }
                                else
                                {
                                    if (rbOnly.Checked) w.WriteLine("mode=only");
                                    foreach (string s in selected)
                                        w.WriteLine("include=" + s);
                                }
                            }
                            dlg.DialogResult = DialogResult.OK;
                            dlg.Close();
                        };
                        dlg.Controls.Add(btnOk);

                        Button btnCancel = new Button();
                        btnCancel.Text = "Cancelar";
                        btnCancel.SetBounds(120, 425, 100, 30);
                        btnCancel.BackColor = Color.FromArgb(80, 80, 80);
                        btnCancel.ForeColor = Color.White;
                        btnCancel.FlatStyle = FlatStyle.Flat;
                        btnCancel.Click += delegate { dlg.DialogResult = DialogResult.Cancel; dlg.Close(); };
                        dlg.Controls.Add(btnCancel);

                        dlg.ShowDialog(this);
                    }
                    SetStatus("Filtro de carpetas actualizado. Usa 'Consultar cambios' para aplicar.");
                }
                catch (Exception ex)
                {
                    Msg("Error al abrir filtro: " + ex.Message, MessageBoxIcon.Error);
                }
            }

            void ConsultarCambios()
            {
                if (busy) return;
                SaveConfig();
                ActualizarPantallas(Cfg.Folder);
                lock (activeClientLock)
                {
                    SetStatus(activeClient != null ? "Cliente conectado (" + activeClientIp + ") - pendientes reportadas: " + (activeClientPending < 0 ? "?" : activeClientPending.ToString()) : "Esperando cliente...");
                }
            }

            void ActualizarPantallas(string serverFolder)
            {
                LimpiarPendiente(txtPendienteServer);
                LimpiarPendiente(txtPendienteCliente);

                var pendServ = CalcularPendientesServer(serverFolder);
                foreach (var e in pendServ)
                {
                    string colorTxt = e.Hash == "DELETED" ? "BORRADO: " : "MODIFICADO: ";
                    AppendPendiente(txtPendienteServer, colorTxt + e.Rel, Color.FromArgb(60, 160, 60));
                }

                Thread t = new Thread(delegate()
                {
                    try
                    {
                        using (Conn c = ConectarCliente())
                        {
                            c.WriteLine("MANIFEST ");
                            Dictionary<string, FileEntry> cliente = new Dictionary<string, FileEntry>(StringComparer.OrdinalIgnoreCase);
                            string linea = c.ReadLine();
                            while (linea != null && linea != "END")
                            {
                                if (linea.StartsWith("M|"))
                                {
                                    FileEntry e = FileEntry.FromLine(linea.Substring(2));
                                    if (e != null) cliente[e.Rel] = e;
                                }
                                linea = c.ReadLine();
                            }
                            Dictionary<string, string> estadoServidor = CargarEstadoServidor(Cfg.Folder);
                            foreach (var kv in cliente)
                            {
                                string rel = kv.Key;
                                FileEntry fe = kv.Value;
                                string hashServidor;
                                if (!estadoServidor.TryGetValue(rel, out hashServidor) || hashServidor != fe.Hash)
                                    AppendPendiente(txtPendienteCliente, "NUEVO/MODIFICADO: " + rel, Color.FromArgb(255, 220, 120));
                            }
                            foreach (var kv in estadoServidor)
                            {
                                if (!cliente.ContainsKey(kv.Key))
                                    AppendPendiente(txtPendienteCliente, "BORRADO en cliente: " + kv.Key, Color.FromArgb(255, 120, 120));
                            }
                        }
                    }
                    catch { }
                });
                t.IsBackground = true;
                t.Start();
            }

            void ToggleModoAuto()
            {
                modoAuto = !modoAuto;
                if (modoAuto)
                {
                    btnModoAuto.Text = "Modo Auto: ON";
                    btnModoAuto.BackColor = Color.FromArgb(60, 160, 60);
                    SetStatus("Modo automático: FUSIÓN activada");
                    if (!watching) StartWatch();
                }
                else
                {
                    btnModoAuto.Text = "Modo Auto: OFF";
                    btnModoAuto.BackColor = Color.FromArgb(120, 60, 60);
                    SetStatus("Modo automático: DESACTIVADO");
                    watching = false;
                    wantWatch = false;
                    btnPause.Text = "Pausar";
                    pausado = false;
                }
            }

            void StartWatch()
            {
                if (pausado) { SetStatus("En pausa: pulsa Reanudar."); return; }
                if (busy) { wantWatch = true; return; }
                watching = true;
                btnPause.Text = "Detener automático";
                SetStatus("Modo automático activo (fusión cada 10 s).");
                Thread t = new Thread(delegate()
                {
                    while (watching)
                    {
                        try
                        {
                            if (modoAuto) FusionarAutomatico();
                            else
                            {
                                try { using (Conn c = ConectarCliente()) { } SetLuz("cliente", Color.FromArgb(120, 220, 140)); }
                                catch { SetLuz("cliente", Color.FromArgb(255, 110, 110)); }
                            }
                        }
                        catch (Exception ex) { SetStatus("Error: " + ex.Message); }
                        Thread.Sleep(10000);
                    }
                });
                t.IsBackground = true;
                t.Start();
            }

            void SaveConfig()
            {
                Cfg.Code = txtCode.Text.Trim();
                Cfg.Folder = txtFolder.Text.Trim();
                if (txtClientIp != null) Cfg.ServerIp = txtClientIp.Text.Trim();
                if (txtPort != null)
                {
                    int p;
                    if (int.TryParse(txtPort.Text.Trim(), out p) && p > 0) Cfg.Port = p;
                }
                Cfg.Save(CfgPath);
            }

            void ApplyAutoStart()
            {
                try
                {
                    string exe = Application.ExecutablePath;
                    string output;
                    if (Cfg.AutoStart)
                    {
                        Sys.Run("schtasks.exe", "/create /tn \"P2PSync Server\" /tr \"\\\"" + exe + "\\\"\" /sc onlogon /rl highest /f", out output);
                        SetStatus("Inicio automático activado.");
                    }
                    else
                    {
                        // schtasks desactivado (falsos positivos AV)
                        SetStatus("Inicio automático desactivado (manual).");
                        SetStatus("Inicio automático desactivado.");
                    }
                }
                catch { }
            }

            void MontarSilenciosoAlArranque()
            {
                // El servidor no monta disco, solo escucha
            }

            void SetBusy(bool b)
            {
                busy = b;
                try
                {
                    Invoke((MethodInvoker)delegate
                    {
                        progress.Visible = b;
                        if (!b) { progress.Style = ProgressBarStyle.Blocks; progress.Value = 0; progress.Maximum = 100; }
                        btnPublicar.Enabled = !b;
                        btnSincronizar.Enabled = !b;
                    });
                }
                catch { }
            }

            void SetProgress(int done, int total, string label)
            {
                try
                {
                    Invoke((MethodInvoker)delegate
                    {
                        if (total <= 0) total = 1;
                        if (done < 0) done = 0;
                        if (done > total) done = total;
                        progress.Style = ProgressBarStyle.Blocks;
                        progress.Maximum = total;
                        progress.Value = done;
                        SetStatus(label + " (" + done + "/" + total + ")");
                    });
                }
                catch { }
            }

            void Log(string msg)
            {
                try
                {
                    Invoke((MethodInvoker)delegate
                    {
                        Color c = Color.FromArgb(220, 225, 235); // blanco suave
                        string m = (msg ?? "").ToLower();
                        if (m.Contains("error") || m.Contains("fail") || m.Contains("rechaz") || m.Contains("deneg") || m.Contains("invál") || m.Contains("inval")) c = Color.FromArgb(255, 110, 110);
                        else if (m.Contains("ok") || m.Contains("publicado") || m.Contains("sincronizado") || m.Contains("recibido") || m.Contains("autenticado") || m.Contains("complet")) c = Color.FromArgb(120, 220, 140);
                        else if (m.Contains("pendiente") || m.Contains("esperando") || m.Contains("consult") || m.Contains("proceso") || m.Contains("conectando") || m.Contains("cola")) c = Color.FromArgb(255, 210, 120);
                        log.SelectionStart = log.TextLength;
                        log.SelectionLength = 0;
                        log.SelectionColor = c;
                        log.AppendText("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + msg + "\r\n");
                        log.SelectionColor = log.ForeColor;
                        log.ScrollToCaret();
                    });
                }
                catch { }
            }
        } // class ServerForm
    } // class ServerMain
} // namespace P2P