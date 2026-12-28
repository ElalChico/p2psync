// ==============================================================================
// P2PSync - CLIENTE (cli.exe) - VENTANA GUI
// Modo MANUAL por defecto (no sincroniza solo).
// - Botón "Publicar": sube cambios locales al servidor.
// - Botón "Sincronizar": trae cambios del servidor a esta carpeta local.
// - Dos terminales: cambios pendientes LOCAL→SERVER y SERVER→LOCAL.
// - Modo automático: FUSIONA cambios (no sobrescribe cambios no publicados del otro lado).
// Protocolo: TCP directo a IP+puerto con clave de 12 dígitos (sin net use, sin Z:).
// ==============================================================================
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace P2P
{
    public static class CliMain
    {
        [STAThread]
        public static int Main(string[] args)
        {
            string logPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "cli-error.log");
            AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
            {
                try { File.AppendAllText(logPath, "[" + DateTime.Now + "]\r\n" + (e.ExceptionObject == null ? "?" : e.ExceptionObject.ToString()) + "\r\n\r\n"); } catch { }
            };
            Application.ThreadException += delegate(object s, ThreadExceptionEventArgs e)
            {
                try { File.AppendAllText(logPath, "[" + DateTime.Now + "] (UI)\r\n" + e.Exception + "\r\n\r\n"); MessageBox.Show("Ocurrió un error (registrado en cli-error.log):\r\n\r\n" + e.Exception.Message, "P2PSync", MessageBoxButtons.OK, MessageBoxIcon.Warning); } catch { }
            };

            bool nuevaInstancia;
            System.Threading.Mutex mutex;
            try { mutex = new System.Threading.Mutex(true, "Global\\P2PSyncClienteUnico", out nuevaInstancia); }
            catch { mutex = new System.Threading.Mutex(true, "P2PSyncClienteUnico", out nuevaInstancia); }
            if (!nuevaInstancia) return 0;

            // El servidor y el cliente NO deben correr a la vez en la misma PC:
            // compiten por la misma carpeta y el estado (.p2pstate), lo que
            // genera pendientes fantasma y confusiones.
            try
            {
                if (System.Diagnostics.Process.GetProcessesByName("server").Length > 0)
                {
                    MessageBox.Show("P2PSync: el servidor (server.exe) está abierto en esta PC.\r\n\r\nCerrarlo antes de abrir el cliente.\r\nTener ambos en la misma máquina provoca conflictos.", "P2PSync", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return 2;
                }
            }
            catch { }

            try
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new CliForm(args));
                return 0;
            }
            catch (Exception ex)
            {
                try { File.AppendAllText(logPath, "[" + DateTime.Now + "] (inicio)\r\n" + ex + "\r\n\r\n"); } catch { }
                MessageBox.Show("No se pudo iniciar P2PSync:\r\n\r\n" + ex.Message + "\r\n\r\nDetalle en: cli-error.log", "P2PSync", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
        }

        // ===================== CONFIG =====================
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

        // ===================== FORMA CLIENTE =====================
        public class CliForm : Form
        {
            Config Cfg;
            string CfgPath;
            TextBox txtIp, txtCode, txtFolder;
            CheckBox chkAutoStart;
            Button btnConectar, btnPublicar, btnSincronizar, btnModoAuto, btnMontar, btnRepair, btnPause, btnDisconnect, btnDetect, btnWatch, btnConsultar, btnFiltro, btnConfig;
            System.Windows.Forms.Timer s_folderDebounce, s_refreshTimer;
            RichTextBox txtPendienteLocal, txtPendienteServer, log;
            ProgressBar progress;
            Label lblStatus, lblLuzConn, lblLuzSync, lblLuzPend;
            Label lblPendienteLocal, lblPendienteServer;
            bool busy, watching, pausado, wantWatch, modoAuto;
            NotifyIcon tray;
            bool reallyExit;
            static string LastShare = "P2PShare";
            static string LastHost = "";
            ToolTip tip;
            static byte[] buf = new byte[81920];

            public CliForm(string[] args)
            {
                CfgPath = Config.ResolvePath("cli-config.txt");
                Cfg = Config.Load(CfgPath);
                for (int i = 0; i < args.Length; i++)
                {
                    if (args[i] == "--ip" && i + 1 < args.Length) Cfg.ServerIp = args[i + 1];
                    else if (args[i] == "--code" && i + 1 < args.Length) Cfg.Code = args[i + 1];
                }
                BuildUi();
                Shown += delegate
                {
                    try
                    {
                        StreamWriter fileLog = new StreamWriter(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "cli.log"), true);
                        fileLog.AutoFlush = true;
                        Console.SetOut(new TeeWriter(new RichLogWriter(log), fileLog));
                    }
                    catch { Console.SetOut(new RichLogWriter(log)); }
                    // No se crean accesos directos ni tareas automáticamente.
                    // AutoStart solo se aplica si el usuario lo activa desde la UI.
                    wantWatch = Directory.Exists(txtFolder.Text);
                    if (!string.IsNullOrEmpty(Cfg.ServerIp) && !string.IsNullOrEmpty(Cfg.Code))
                        DetectProjects(false);
                    else if (wantWatch) StartWatch();
                    modoAuto = false;
                    btnModoAuto.Text = "Modo Auto: OFF";
                    btnModoAuto.BackColor = Color.FromArgb(120, 60, 60);

                    // Análisis inicial de la carpeta + refresco de pendientes
                    // cada 15 s (con caché de metadatos el re-análisis es rápido).
                    P2P.Util.Ignore.EnsureExcludeFile();
                    AnalizarCarpeta();
                    s_refreshTimer = new System.Windows.Forms.Timer();
                    s_refreshTimer.Interval = 15000;
                    s_refreshTimer.Tick += delegate { AnalizarCarpeta(); };
                    s_refreshTimer.Start();
                };
            }

            // ---------- Utilidades UI ----------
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
                    Invoke((MethodInvoker)delegate
                    {
                        lblStatus.Text = texto;
                        lblStatus.ForeColor = color;
                    });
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
                try
                {
                    Invoke((MethodInvoker)delegate
                    {
                        Color c = icon == MessageBoxIcon.Error ? Color.FromArgb(255,110,110)
                                : icon == MessageBoxIcon.Warning ? Color.FromArgb(255,210,120)
                                : Color.FromArgb(120,220,140);
                        log.SelectionStart = log.TextLength;
                        log.SelectionLength = 0;
                        log.SelectionColor = c;
                        log.AppendText("   " + tag + text.Replace("\r", "").Replace("\n", "\r\n   ") + "\r\n");
                        log.SelectionColor = log.ForeColor;
                        log.ScrollToCaret();
                    });
                }
                catch { }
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

            class PendLinea { public string Texto; public Color Color; }

            // Actualiza un cuadro de pendientes en UN solo Invoke, con máximo
            // de líneas visibles. (Actualizar línea por línea con miles de
            // entradas ahoga al hilo de la UI: cada AppendText sobre un
            // RichTextBox creciente es O(n) y el resto de la app queda parada.)
            const int s_maxPendLineas = 300;
            void SetPendienteBox(RichTextBox box, List<PendLinea> lineas)
            {
                try
                {
                    if (!box.IsHandleCreated || lineas == null) return;
                    int total = lineas.Count;
                    List<PendLinea> muestra = total > s_maxPendLineas ? lineas.GetRange(0, s_maxPendLineas) : lineas;
                    box.Invoke((MethodInvoker)delegate
                    {
                        box.Clear();
                        foreach (PendLinea p in muestra)
                        {
                            box.SelectionStart = box.TextLength;
                            box.SelectionLength = 0;
                            box.SelectionColor = p.Color;
                            box.AppendText(p.Texto + "\r\n");
                        }
                        if (total > muestra.Count)
                        {
                            box.SelectionStart = box.TextLength;
                            box.SelectionLength = 0;
                            box.SelectionColor = Color.FromArgb(150, 150, 150);
                            box.AppendText("... y " + (total - muestra.Count).ToString() + " más. Usa el filtro de carpetas o las exclusiones para reducir la lista.\r\n");
                        }
                        box.SelectionColor = box.ForeColor;
                        box.SelectionStart = 0;
                        box.ScrollToCaret();
                    });
                }
                catch { }
            }

            // Verdadero si algún segmento de la ruta cae en las exclusiones
            // (node_modules, .git, bin, obj...). Evita hacer File.Exists sobre
            // miles de entradas irrelevantes del .p2pstate en cada análisis.
            bool RutaIgnorada(string rel)
            {
                if (string.IsNullOrEmpty(rel)) return false;
                foreach (string seg in rel.Split('\\', '/'))
                {
                    if (seg == "") continue;
                    if (P2P.Util.Ignore.IsIgnoredDir(seg) || P2P.Util.Ignore.IsIgnoredFile(seg)) return true;
                }
                return false;
            }

            // ---------- UI ----------
            void BuildUi()
            {
                Text = "P2PSync · Cliente";
                Width = 940;
                Height = 680;
                FormBorderStyle = FormBorderStyle.Sizable;
                MaximizeBox = true;
                MinimumSize = new Size(820, 600);
                StartPosition = FormStartPosition.CenterScreen;
                BackColor = Color.FromArgb(18, 22, 30);
                ForeColor = Color.White;
                Font = new Font("Segoe UI", 9f);

                Label title = new Label();
                title.Text = "P2PSync · Cliente";
                title.Font = new Font("Segoe UI", 13f, FontStyle.Bold);
                title.ForeColor = Color.FromArgb(120, 220, 140);
                title.SetBounds(15, 10, 300, 28);
                Controls.Add(title);

                // ---- Conexión ----
                Controls.Add(MakeLabel("IP servidor:", 15, 46, 70));
                txtIp = MakeText(Cfg.ServerIp, 90, 44, 150);
                Controls.Add(txtIp);
                AgregarTip(txtIp, "IP de la PC servidor (ej: 192.168.1.92)");

                Controls.Add(MakeLabel("Clave:", 250, 46, 50));
                txtCode = MakeText(Cfg.Code, 300, 44, 140);
                Controls.Add(txtCode);
                AgregarTip(txtCode, "Clave de 12 dígitos que muestra server.exe");

                btnConectar = MakeButton("Conectar", 450, 44, 110, Color.FromArgb(60, 120, 200));
                btnConectar.Click += delegate { Conectar(); };
                Controls.Add(btnConectar);
                AgregarTip(btnConectar, "Conecta con el servidor");

                btnConsultar = MakeButton("Consultar cambios", 570, 44, 140, Color.FromArgb(70, 110, 160));
                btnConsultar.Click += delegate { ConsultarCambios(); };
                Controls.Add(btnConsultar);
                AgregarTip(btnConsultar, "Actualiza pendientes y estado (server y local) en una sola pasada");

                btnFiltro = MakeButton("Carpetas (filtro)", 720, 44, 130, Color.FromArgb(90, 90, 120));
                btnFiltro.Click += delegate { AbrirDialogoFiltro(); };
                Controls.Add(btnFiltro);
                AgregarTip(btnFiltro, "Seleccionar qué carpetas incluir/excluir de la sincronización");

                Controls.Add(MakeLabel("Carpeta local:", 15, 79, 75));
                txtFolder = MakeText(Cfg.LocalFolder, 90, 77, 300);
                Controls.Add(txtFolder);
                AgregarTip(txtFolder, "Carpeta local que se sincroniza. Al cambiarla se analiza al instante y se listan los pendientes.");
                // Al escribir/cambiar la carpeta: análisis diferido (1.5 s) sin congelar la UI
                txtFolder.TextChanged += delegate { ProgramarAnalisisCarpeta(); };

                Button btnExaminar = MakeButton("Examinar...", 395, 77, 100, Color.FromArgb(80, 80, 80));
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
                AgregarTip(btnExaminar, "Elegir la carpeta local con el selector de Windows.");

                btnConfig = MakeButton("⚙ Configuración", 505, 77, 140, Color.FromArgb(70, 80, 110));
                btnConfig.Click += delegate { AbrirConfiguracion(); };
                Controls.Add(btnConfig);
                AgregarTip(btnConfig, "Abrir la ventana de configuración: carpeta, IP, puerto, clave y exclusiones (node_modules, .git, bin, obj, etc.).");

                btnDetect = MakeButton("Detectar proyectos", 795, 77, 100, Color.FromArgb(80, 80, 80));
                btnDetect.Click += delegate { DetectProjects(true); };
                Controls.Add(btnDetect);
                AgregarTip(btnDetect, "Buscar carpetas con proyecto en el disco y conectarlas.");

                // ---- Acciones principales ----
                btnPublicar = MakeButton("Publicar → Server", 15, 114, 150, Color.FromArgb(60, 160, 60));
                btnPublicar.Click += delegate { Publicar(); };
                Controls.Add(btnPublicar);
                AgregarTip(btnPublicar, "Sube los cambios de ESTA carpeta local al servidor (nuevos, modificados o borrados).");

                btnSincronizar = MakeButton("Sincronizar ← Server", 175, 114, 150, Color.FromArgb(60, 120, 200));
                btnSincronizar.Click += delegate { Sincronizar(); };
                Controls.Add(btnSincronizar);
                AgregarTip(btnSincronizar, "Trae los cambios del servidor y los aplica en ESTA carpeta local.");

                btnModoAuto = MakeButton("Modo Auto: OFF", 335, 114, 150, Color.FromArgb(120, 60, 60));
                btnModoAuto.Click += delegate { ToggleModoAuto(); };
                Controls.Add(btnModoAuto);
                AgregarTip(btnModoAuto, "Modo automático (DESACTIVADO por defecto). Si lo activas, se fusionan cambios cada 10 s sin sobrescribir cambios no publicados del otro lado.");

                btnPause = MakeButton("Pausar", 495, 114, 90, Color.FromArgb(160, 100, 40));
                btnPause.Click += delegate
                {
                    pausado = !pausado;
                    btnPause.Text = pausado ? "Reanudar" : "Pausar";
                    SetStatus(pausado ? "PAUSADO" : "Reanudado");
                };
                Controls.Add(btnPause);
                AgregarTip(btnPause, "Pausar temporalmente el modo automático sin cerrar la conexión.");

                btnDisconnect = MakeButton("Desconectar", 595, 114, 100, Color.FromArgb(160, 60, 60));
                btnDisconnect.Click += delegate { Desconectar(); };
                Controls.Add(btnDisconnect);
                AgregarTip(btnDisconnect, "Detener el modo automático y dejar de consultar al servidor.");

                btnWatch = MakeButton("Detener automático", 705, 114, 120, Color.FromArgb(160, 100, 40));
                btnWatch.Click += delegate
                {
                    if (!watching) StartWatch();
                    else { watching = false; wantWatch = false; btnWatch.Text = "Activar automático"; SetStatus("Modo automático detenido."); }
                };
                Controls.Add(btnWatch);
                btnWatch.Visible = false;
                AgregarTip(btnWatch, "Detener modo automático.");

                // ---- Dos terminales de pendientes ----
                lblPendienteLocal = new Label();
                lblPendienteLocal.Text = "Pendientes LOCAL → SERVIDOR (sin publicar)";
                lblPendienteLocal.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
                lblPendienteLocal.ForeColor = Color.FromArgb(255, 200, 90);
                lblPendienteLocal.SetBounds(15, 155, 430, 20);
                Controls.Add(lblPendienteLocal);

                txtPendienteLocal = new RichTextBox();
                txtPendienteLocal.ReadOnly = true;
                txtPendienteLocal.BackColor = Color.FromArgb(10, 12, 16);
                txtPendienteLocal.ForeColor = Color.FromArgb(255, 220, 120);
                txtPendienteLocal.Font = new Font("Consolas", 8.5f);
                txtPendienteLocal.SetBounds(15, 178, 430, 150);
                Controls.Add(txtPendienteLocal);

                lblPendienteServer = new Label();
                lblPendienteServer.Text = "Pendientes SERVIDOR → LOCAL (sin publicar)";
                lblPendienteServer.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
                lblPendienteServer.ForeColor = Color.FromArgb(120, 220, 140);
                lblPendienteServer.SetBounds(455, 155, 430, 20);
                Controls.Add(lblPendienteServer);

                txtPendienteServer = new RichTextBox();
                txtPendienteServer.ReadOnly = true;
                txtPendienteServer.BackColor = Color.FromArgb(10, 12, 16);
                txtPendienteServer.ForeColor = Color.FromArgb(120, 220, 140);
                txtPendienteServer.Font = new Font("Consolas", 8.5f);
                txtPendienteServer.SetBounds(455, 178, 430, 150);
                Controls.Add(txtPendienteServer);

                // ---- Log ----
                lblStatus = new Label();
                lblStatus.Text = "Listo.";
                lblStatus.ForeColor = Color.FromArgb(120, 220, 140);
                lblStatus.SetBounds(15, 340, 700, 20);
                Controls.Add(lblStatus);

                log = new RichTextBox();
                log.ReadOnly = true;
                log.ScrollBars = RichTextBoxScrollBars.Vertical;
                log.BackColor = Color.FromArgb(8, 10, 14);
                log.ForeColor = Color.FromArgb(200, 210, 220);
                log.Font = new Font("Consolas", 8.5f);
                log.SetBounds(15, 362, 900, 220);
                log.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
                Controls.Add(log);

                progress = new ProgressBar();
                progress.SetBounds(15, 344, 400, 10);
                progress.Visible = false;
                Controls.Add(progress);

                // Ajusta la ventana al área de trabajo (escala si la pantalla es pequeña)
                UiFit.Fit(this, 940, 680, 820, 600);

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
                tray.Text = "P2PSync - Cliente";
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
                    tray.BalloonTipTitle = "P2PSync Cliente";
                    tray.BalloonTipText = "Sigue funcionando en segundo plano.";
                    tray.BalloonTipIcon = ToolTipIcon.Info;
                    tray.Visible = true;
                    tray.ShowBalloonTip(3000);
                }
                catch { }
            }

            void RecibirPush(Conn c, string local)
            {
                int total = 0;
                int done = 0;
                string line = c.ReadLine();
                while (line != null && line != "PUSH_END")
                {
                    if (line.StartsWith("PUSH_START|")) { int.TryParse(line.Substring(11), out total); done = 0; line = c.ReadLine(); continue; }
                    if (line.StartsWith("F|"))
                    {
                        FileEntry fe = FileEntry.FromLine(line.Substring(2));
                        if (fe == null) { line = c.ReadLine(); continue; }
                        string full = Path.Combine(local, fe.Rel);
                        string padre = Path.GetDirectoryName(full);
                        if (!string.IsNullOrEmpty(padre)) Directory.CreateDirectory(padre);
                        string tmp = full + ".part-" + Guid.NewGuid().ToString("N");
                        using (FileStream fs = new FileStream(tmp, FileMode.Create, FileAccess.Write))
                        {
                            long left = fe.Size;
                            while (left > 0)
                            {
                                int chunk = (int)Math.Min(buf.Length, left);
                                c.ReadExact(buf, chunk);
                                fs.Write(buf, 0, chunk);
                                left -= chunk;
                            }
                        }
                        if (P2P.Util.Sha256File(tmp) == fe.Hash)
                        {
                            if (File.Exists(full)) File.Delete(full);
                            File.Move(tmp, full);
                            c.WriteLine("OK");
                            done++;
                            SetProgress(done, total, "Recibiendo " + fe.Rel);
                        }
                        else { File.Delete(tmp); c.WriteLine("FAIL|" + fe.Rel + "|hash"); }
                    }
                    line = c.ReadLine();
                }
                GuardarEstadoLocal(publicar: false, local: local);
                ActualizarPantallas(local);
            }

            // ---------- Conexión ----------
            Conn Connect()
            {
                if (string.IsNullOrEmpty(Cfg.ServerIp)) throw new Exception("Falta la IP del servidor");
                if (string.IsNullOrEmpty(Cfg.Code)) throw new Exception("Falta la clave");
                TcpClient tcp = new TcpClient();
                IAsyncResult ar = tcp.BeginConnect(Cfg.ServerIp, Cfg.Port, null, null);
                if (!ar.AsyncWaitHandle.WaitOne(8000))
                {
                    tcp.Close();
                    throw new Exception("No se pudo conectar a " + Cfg.ServerIp + ":" + Cfg.Port + " (tiempo de espera agotado). Revisa: que el servidor esté abierto, la IP sea correcta y estén en la misma red.");
                }
                tcp.EndConnect(ar);
                Conn c = new Conn(tcp);
                string saludo = c.ReadLine();
                if (saludo != null && saludo.StartsWith("DENIED"))
                {
                    c.Dispose();
                    throw new Exception("El servidor rechazó la conexión (clave incorrecta o IP no permitida).");
                }
                if (saludo == null || !saludo.StartsWith("AUTH "))
                {
                    c.Dispose();
                    throw new Exception("Respuesta inesperada del servidor (¿seguro que P2PSync escucha en ese puerto/IP?).");
                }
                string codigoServidor = saludo.Substring(5).Trim();
                if (!string.Equals(codigoServidor, Cfg.Code.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    c.Dispose();
                    throw new Exception("La clave no coincide con la del servidor");
                }
                c.WriteLine("OK");
                string resp = c.ReadLine();
                if (resp != null && resp.StartsWith("DENIED"))
                {
                    c.Dispose();
                    throw new Exception("El servidor rechazó la conexión (clave incorrecta o IP no permitida).");
                }
                if (resp == null || !resp.StartsWith("OK"))
                {
                    c.Dispose();
                    throw new Exception("El servidor rechazó la conexión (clave incorrecta o IP no permitida).");
                }
                foreach (string part in resp.Split('|'))
                {
                    if (part.StartsWith("share=")) LastShare = part.Substring(6);
                    else if (part.StartsWith("host=")) LastHost = part.Substring(5);
                }
                return c;
            }

            void Conectar()
            {
                if (busy) { SetStatus("Otra operación en curso, espera a que termine..."); return; }
                SaveConfig();
                SetBusy(true);
                SetStatus("Conectando...");
                Thread t = new Thread(delegate()
                {
                    try
                    {
                        using (Conn c = Connect()) { }
                        SetStatus("Conectado al servidor ✔");
                        Msg("Conectado al servidor " + Cfg.ServerIp, MessageBoxIcon.Information);
                        StartWatch();   // presencia: consulta cada 10 s (el server lo ve conectado)
                        DetectProjects(false);
                    }
                    catch (Exception ex)
                    {
                        SetStatus("Sin conexión");
                        Msg("No se pudo conectar:\n" + ex.Message, MessageBoxIcon.Error);
                    }
                    finally { SetBusy(false); }
                });
                t.IsBackground = true;
                t.Start();
            }

            void Desconectar()
            {
                watching = false;
                wantWatch = false;
                btnModoAuto.Text = "Modo Auto: OFF";
                btnModoAuto.BackColor = Color.FromArgb(120, 60, 60);
                modoAuto = false;
                SetStatus("Desconectado.");
            }

            void DetectProjects(bool showDialog)
            {
                if (busy) return;
                SaveConfig();
                if (string.IsNullOrEmpty(Cfg.ServerIp) || string.IsNullOrEmpty(Cfg.Code))
                {
                    if (showDialog) Msg("Completa IP y clave.", MessageBoxIcon.Information);
                    return;
                }
                SetBusy(true);
                SetStatus("Conectando...");
                Thread t = new Thread(delegate()
                {
                    try
                    {
                        using (Conn c = Connect())
                        {
                            SetStatus("Conectado al servidor");
                            StartWatch();   // presencia: consulta cada 10 s
                        }
                    }
                    catch (Exception ex)
                    {
                        SetStatus("Sin conexión: " + ex.Message);
                        if (showDialog) Msg("No se pudo conectar:\n" + ex.Message, MessageBoxIcon.Warning);
                    }
                    finally { SetBusy(false); }
                });
                t.IsBackground = true;
                t.Start();
            }

            // ---------- Modo automático (FUSIÓN, no sobrescritura) ----------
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
                if (watching) return;   // ya hay un sondeo en marcha
                if (pausado) { SetStatus("En pausa: pulsa Reanudar."); return; }
                if (busy) { wantWatch = true; return; }
                string local = txtFolder.Text.Trim();
                if (!Directory.Exists(local)) { Msg("La carpeta local no existe:\n" + local, MessageBoxIcon.Warning); return; }
                watching = true;
                btnWatch.Text = "Detener automático";
                btnWatch.Visible = true;
                btnModoAuto.Visible = true;
                SetStatus(modoAuto
                    ? "Modo automático activo: FUSIÓN cada 10 s."
                    : "Conectado al servidor: consulta cada 10 s (el server lo muestra conectado). Modo Auto OFF: no fusiona solo.");
                Thread t = new Thread(delegate()
                {
                    while (watching)
                    {
                        try
                        {
                            if (modoAuto)
                            {
                                FusionarAutomatico(local, "");
                            }
                            else
                            {
                                PollServerStatus(local);
                            }
                        }
                        catch (Exception ex) { SetStatus("Error: " + ex.Message); }
                        Thread.Sleep(10000);
                    }
                });
                t.IsBackground = true;
                t.Start();
            }

            void ConsultarCambios()
            {
                if (busy) { SetStatus("Otra operación en curso, espera a que termine..."); return; }
                SaveConfig();
                string local = txtFolder.Text.Trim();
                if (!Directory.Exists(local)) { Msg("La carpeta local no existe.\n" + local, MessageBoxIcon.Warning); return; }
                P2P.Util.InvalidarManifestCache(local);
                SetStatus("Consultando cambios...");
                // TODO el trabajo de red/cálculo va en hilo de fondo: la ventana NUNCA se congela
                Thread t = new Thread(delegate()
                {
                    try { PollServerStatus(local); }
                    catch (Exception ex) { SetStatus("Error al consultar: " + ex.Message); }
                });
                t.IsBackground = true;
                t.Start();
            }

            // ---------- Análisis de la carpeta en tiempo real ----------
            // Al cambiar la carpeta se programa un análisis diferido (1.5 s)
            // para no recalcular con cada tecla.
            void ProgramarAnalisisCarpeta()
            {
                try
                {
                    if (s_folderDebounce == null)
                    {
                        s_folderDebounce = new System.Windows.Forms.Timer();
                        s_folderDebounce.Interval = 1500;
                        s_folderDebounce.Tick += delegate
                        {
                            s_folderDebounce.Stop();
                            AnalizarCarpeta();
                        };
                    }
                    s_folderDebounce.Stop();
                    s_folderDebounce.Start();
                }
                catch { }
            }

            int s_analizando;

            // Analiza la carpeta local en segundo plano y actualiza la lista de
            // pendientes. Con la caché de metadatos el re-análisis es rápido:
            // solo se lee (hash) lo que cambió de tamaño o fecha.
            // Guarda Interlocked: el refresco de 15 s no apila análisis.
            void AnalizarCarpeta()
            {
                string local = txtFolder.Text.Trim();
                if (string.IsNullOrEmpty(local) || !Directory.Exists(local)) return;
                if (busy) return;   // hay una operación en curso; al terminar se refresca
                if (System.Threading.Interlocked.CompareExchange(ref s_analizando, 1, 0) != 0) return;   // ya hay un análisis en curso
                Thread t = new Thread(delegate()
                {
                    try
                    {
                        var pend = CalcularPendientesLocal(local);
                        List<PendLinea> lineas = new List<PendLinea>();
                        if (pend.Count == 0)
                            lineas.Add(new PendLinea { Texto = "Sin cambios pendientes: la carpeta está al día.", Color = Color.FromArgb(120, 170, 120) });
                        foreach (var e in pend)
                        {
                            string colorTxt = e.Hash == "DELETED" ? "BORRADO: " : "MODIFICADO: ";
                            lineas.Add(new PendLinea { Texto = colorTxt + e.Rel, Color = Color.FromArgb(255, 200, 120) });
                        }
                        SetPendienteBox(txtPendienteLocal, lineas);
                    }
                    catch { }
                    finally { System.Threading.Interlocked.Exchange(ref s_analizando, 0); }
                });
                t.IsBackground = true;
                t.Start();
            }

            // ---------- Configuración ----------
            void AbrirConfiguracion()
            {
                try
                {
                    using (Form dlg = new Form())
                    {
                        dlg.Text = "P2PSync · Configuración (cliente)";
                        dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
                        dlg.StartPosition = FormStartPosition.CenterParent;
                        dlg.BackColor = Color.FromArgb(18, 22, 30);
                        dlg.ForeColor = Color.White;
                        dlg.Font = new Font("Segoe UI", 9f);
                        dlg.ClientSize = new Size(560, 505);
                        dlg.MaximizeBox = false;
                        dlg.MinimizeBox = false;

                        int y = 15;
                        Label mkL(string t) { Label l = new Label(); l.Text = t; l.SetBounds(15, y + 3, 130, 20); l.ForeColor = Color.FromArgb(170, 180, 195); return l; }
                        TextBox mkT(string v, int w) { TextBox t = new TextBox(); t.Text = v; t.SetBounds(150, y, w, 24); t.BackColor = Color.FromArgb(30, 35, 45); t.ForeColor = Color.White; t.BorderStyle = BorderStyle.FixedSingle; return t; }

                        dlg.Controls.Add(mkL("Carpeta local:"));
                        TextBox tFolder = mkT(Cfg.LocalFolder, 390); dlg.Controls.Add(tFolder); y += 34;
                        dlg.Controls.Add(mkL("IP servidor:"));
                        TextBox tIp = mkT(Cfg.ServerIp, 180); dlg.Controls.Add(tIp); y += 34;
                        dlg.Controls.Add(mkL("Puerto:"));
                        TextBox tPort = mkT(Cfg.Port.ToString(), 80); dlg.Controls.Add(tPort); y += 34;
                        dlg.Controls.Add(mkL("Clave:"));
                        TextBox tCode = mkT(Cfg.Code, 180); dlg.Controls.Add(tCode); y += 34;

                        Label lEx = new Label();
                        lEx.Text = "Exclusiones (una por línea; # comenta). Se aplican al analizar y sincronizar:";
                        lEx.SetBounds(15, y, 530, 20); lEx.ForeColor = Color.FromArgb(170, 180, 195); dlg.Controls.Add(lEx); y += 24;
                        TextBox tEx = new TextBox();
                        tEx.Multiline = true;
                        tEx.ScrollBars = ScrollBars.Vertical;
                        tEx.Font = new Font("Consolas", 8.5f);
                        tEx.BackColor = Color.FromArgb(10, 12, 16);
                        tEx.ForeColor = Color.FromArgb(200, 210, 220);
                        tEx.SetBounds(15, y, 530, 260);
                        try
                        {
                            P2P.Util.Ignore.EnsureExcludeFile();
                            tEx.Text = File.ReadAllText(P2P.Util.Ignore.ExcludeFilePath());
                        }
                        catch { tEx.Text = string.Join("\r\n", P2P.Util.Ignore.DefaultPatterns); }
                        dlg.Controls.Add(tEx); y += 266;

                        Button btnDef = MakeButton("Restaurar predeterminadas", 15, y, 180, Color.FromArgb(90, 90, 120));
                        btnDef.Click += delegate { tEx.Text = string.Join("\r\n", P2P.Util.Ignore.DefaultPatterns); };
                        dlg.Controls.Add(btnDef);

                        Button btnGuardar = new Button();
                        btnGuardar.Text = "Guardar";
                        btnGuardar.SetBounds(340, y, 95, 28);
                        btnGuardar.FlatStyle = FlatStyle.Flat;
                        btnGuardar.BackColor = Color.FromArgb(60, 160, 60);
                        btnGuardar.ForeColor = Color.White;
                        btnGuardar.Click += delegate
                        {
                            try
                            {
                                Cfg.LocalFolder = tFolder.Text.Trim();
                                Cfg.ServerIp = tIp.Text.Trim();
                                Cfg.Code = tCode.Text.Trim();
                                int p;
                                if (int.TryParse(tPort.Text.Trim(), out p) && p > 0) Cfg.Port = p;
                                File.WriteAllText(P2P.Util.Ignore.ExcludeFilePath(), tEx.Text, new UTF8Encoding(false));
                                P2P.Util.Ignore.Reload();
                                P2P.Util.InvalidarManifestCache(Cfg.LocalFolder);
                                // Reflejar en la ventana principal (txtFolder.Text
                                // dispara el re-análisis de la carpeta)
                                txtIp.Text = Cfg.ServerIp;
                                txtCode.Text = Cfg.Code;
                                txtFolder.Text = Cfg.LocalFolder;
                                SaveConfig();
                                AnalizarCarpeta();   // por si solo cambiaron las exclusiones
                                SetStatus("Configuración guardada. Exclusiones aplicadas.");
                                D("Configuración: carpeta=" + Cfg.LocalFolder + " ip=" + Cfg.ServerIp + " puerto=" + Cfg.Port);
                                dlg.DialogResult = DialogResult.OK;
                                dlg.Close();
                            }
                            catch (Exception ex) { Msg("Error al guardar: " + ex.Message, MessageBoxIcon.Error); }
                        };
                        dlg.Controls.Add(btnGuardar);

                        Button btnCancelar = new Button();
                        btnCancelar.Text = "Cancelar";
                        btnCancelar.SetBounds(445, y, 100, 28);
                        btnCancelar.FlatStyle = FlatStyle.Flat;
                        btnCancelar.BackColor = Color.FromArgb(80, 80, 90);
                        btnCancelar.ForeColor = Color.White;
                        btnCancelar.Click += delegate { dlg.DialogResult = DialogResult.Cancel; dlg.Close(); };
                        dlg.Controls.Add(btnCancelar);

                        dlg.ShowDialog(this);
                    }
                }
                catch (Exception ex) { Msg("Error al abrir configuración: " + ex.Message, MessageBoxIcon.Error); }
            }

            void AbrirDialogoFiltro()
            {
                string local = txtFolder.Text.Trim();
                if (!Directory.Exists(local)) { Msg("La carpeta local no existe.\n" + local, MessageBoxIcon.Warning); return; }
                try
                {
                    List<string> dirs = new List<string>();
                    foreach (string d in Directory.GetDirectories(local))
                    {
                        string name = Path.GetFileName(d);
                        if (P2P.Util.Ignore.IsIgnoredDir(name)) continue;
                        dirs.Add(name);
                    }
                    dirs.Sort(StringComparer.OrdinalIgnoreCase);

                    // Cargar filtro actual
                    string filterPath = Path.Combine(local, ".p2psync-filters.txt");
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
                        dlg.Text = "Filtro de carpetas - " + local;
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

            void PollServerStatus(string local)
            {
                if (busy) return;
                try
                {
                    SaveConfigFromUi();
                } catch { }
                try
                {
                    List<FileEntry> pendientes = CalcularPendientesLocal(local);
                    using (Conn c = Connect())
                    {
                        c.WriteLine("STATUS|" + pendientes.Count);
                        string resp = c.ReadLine();
                        if (resp != null && resp.StartsWith("PUSH_START|"))
                        {
                            SetBusy(true);
                            try
                            {
                                // Proceso el stream en línea: PUSH_START|n[|bytesTotal]
                                // (el segundo campo lo manda el server v1.5.1+; si no
                                // viene, el progreso usa la cantidad de archivos).
                                int total = 0;
                                long totalBytes = 0;
                                string[] pp = resp.Substring(11).Split('|');
                                int.TryParse(pp[0], out total);
                                if (pp.Length > 1) long.TryParse(pp[1], out totalBytes);
                                int done = 0;
                                long recBytes = 0;
                                D("El servidor envía " + total + " archivo(s)...");
                                SetStatus("Recibiendo actualización del servidor (" + total + " archivo(s))...");
                                string line = c.ReadLine();
                                while (line != null && line != "PUSH_END")
                                {
                                    if (line.StartsWith("DEL|"))
                                    {
                                        // El servidor borró este archivo: se borra localmente
                                        string relDel = line.Substring(4);
                                        try
                                        {
                                            string fullDel = Path.Combine(local, relDel);
                                            if (File.Exists(fullDel)) File.Delete(fullDel);
                                            ActualizarEstadoUnoLocal(local, relDel, null);
                                            D("Borrado local (según servidor): " + relDel);
                                        }
                                        catch { }
                                    }
                                    else if (line.StartsWith("F|"))
                                    {
                                        FileEntry fe = FileEntry.FromLine(line.Substring(2));
                                        if (fe != null)
                                        {
                                            D("Recibiendo (" + (done + 1) + "/" + total + "): " + fe.Rel);
                                            string full = Path.Combine(local, fe.Rel);
                                            string padre = Path.GetDirectoryName(full);
                                            if (!string.IsNullOrEmpty(padre)) Directory.CreateDirectory(padre);
                                            string tmp = full + ".part-" + Guid.NewGuid().ToString("N");
                                            using (FileStream fs = new FileStream(tmp, FileMode.Create, FileAccess.Write))
                                            {
                                                long left = fe.Size;
                                                while (left > 0)
                                                {
                                                    int chunk = (int)Math.Min(buf.Length, left);
                                                    c.ReadExact(buf, chunk);
                                                    fs.Write(buf, 0, chunk);
                                                    left -= chunk;
                                                    // progreso real por chunk
                                                    SetProgressBytes(recBytes + (fe.Size - left), totalBytes, done, total, "Recibiendo " + fe.Rel);
                                                }
                                            }
                                            if (P2P.Util.Sha256File(tmp) == fe.Hash)
                                            {
                                                if (File.Exists(full)) File.Delete(full);
                                                File.Move(tmp, full);
                                                c.WriteLine("OK");
                                                done++;
                                                recBytes += fe.Size;
                                            }
                                            else { File.Delete(tmp); c.WriteLine("FAIL|" + fe.Rel + "|hash"); }
                                        }
                                    }
                                    line = c.ReadLine();
                                }
                                SetProgressBytes(recBytes, totalBytes > 0 ? totalBytes : recBytes, done, total, "Actualización recibida");
                                GuardarEstadoLocal(publicar: false, local: local);
                                ActualizarPantallas(local);
                                SetStatus("Actualización recibida del servidor: " + done + " archivo(s)" + (totalBytes > 0 ? " (" + Mb(recBytes) + ")" : ""));
                            }
                            finally { SetBusy(false); }
                        }
                        else if (resp != null && resp.StartsWith("PULL_REQUESTED"))
                        {
                            // El servidor pidió los cambios locales: se publican (subida) y se avisa que terminó
                            SetStatus("El servidor pidió tus cambios: publicando...");
                            int nPub = PublicarCore(local, true);
                            try { c.WriteLine("PULL_DONE"); } catch { }
                            SetStatus("Cambios enviados al servidor: " + nPub + " archivo(s)");
                        }
                        else
                        {
                            // OK|STATUS o OK|NOPENDING
                            ActualizarPantallas(local);
                            SetStatus("Conectado. Pendientes locales: " + pendientes.Count + (resp != null && resp.Contains("NOPENDING") ? " | Servidor sin pendientes" : ""));
                        }
                        try { c.WriteLine("BYE"); } catch { }
                    }
                }
                catch (Exception ex)
                {
                    SetStatus("Sin conexión: " + ex.Message);
                }
            }

            void SaveConfigFromUi()
            {
                try
                {
                    Invoke((MethodInvoker)delegate { SaveConfig(); });
                }
                catch { SaveConfig(); }
            }

            // ---------- FUSIÓN automática ----------
            void FusionarAutomatico(string local, string sub)
            {
                if (busy) { SetStatus("Otra operación en curso, espera a que termine..."); return; }
                SetBusy(true);
                Thread t = new Thread(delegate()
                {
                    try
                    {
                        // 1. Calcular cambios locales pendientes
                        List<FileEntry> pendientesLocal = CalcularPendientesLocal(local);
                        D("Fusión: pendientes locales = " + pendientesLocal.Count);

                        // 2. Publicar cambios locales al servidor
                        if (pendientesLocal.Count > 0)
                        {
                            int totalPub = pendientesLocal.Count;
                            int iPub = 0;
                            int donePub = 0;
                            long totalPubBytes = 0;
                            foreach (FileEntry e in pendientesLocal) if (e.Hash != "DELETED") totalPubBytes += e.Size;
                            long sentPubBytes = 0;
                            using (Conn c = Connect())
                            {
                                foreach (FileEntry e in pendientesLocal)
                                {
                                    iPub++;
                                    bool ok = false;
                                    long fileBytes = 0;
                                    try
                                    {
                                        if (e.Hash == "DELETED")
                                        {
                                            c.WriteLine("DEL|" + e.Rel);
                                            string rDel = c.ReadLine();
                                            ok = rDel != null && rDel.StartsWith("OK");
                                            if (ok) { donePub++; ActualizarEstadoUnoLocal(local, e.Rel, null); }
                                        }
                                        else
                                        {
                                            FileEntry ef = e;
                                            ok = EnviarArchivo(c, e, local, delegate(long b)
                                            {
                                                SetProgressBytes(sentPubBytes + b, totalPubBytes, donePub, totalPub, "Fusión: enviando " + ef.Rel);
                                            });
                                            if (ok) { fileBytes = e.Size; donePub++; sentPubBytes += fileBytes; ActualizarEstadoUnoLocal(local, e.Rel, e.Hash); }
                                        }
                                    }
                                    catch { }
                                    if (!ok) D("Fusión: el servidor NO confirmó: " + e.Rel);
                                }
                                try { c.WriteLine("BYE"); } catch { }
                            }
                        }

                        // 3. Traer cambios del servidor
                        using (Conn c = Connect())
                        {
                            c.WriteLine("MANIFEST " + sub);
                            Dictionary<string, FileEntry> servidor = new Dictionary<string, FileEntry>(StringComparer.OrdinalIgnoreCase);
                            string linea = c.ReadLine();
                            while (linea != null && linea != "END")
                            {
                                if (linea.StartsWith("M|"))
                                {
                                    FileEntry e = FileEntry.FromLine(linea.Substring(2));
                                    if (e != null) servidor[e.Rel] = e;
                                }
                                linea = c.ReadLine();
                            }

                            Dictionary<string, string> estadoLocal = CargarEstadoLocal(local);
                            List<FileEntry> paraBajar = new List<FileEntry>();
                            foreach (var kv in servidor)
                            {
                                string rel = kv.Key;
                                FileEntry fe = kv.Value;
                                string hashLocal;
                                if (!estadoLocal.TryGetValue(rel, out hashLocal) || hashLocal != fe.Hash)
                                {
                                    paraBajar.Add(fe);
                                }
                            }

                            // Borrados en servidor que existían localmente publicados
                            foreach (var kv in estadoLocal)
                            {
                                string rel = kv.Key;
                                if (!servidor.ContainsKey(rel))
                                {
                                    string full = Path.Combine(local, rel);
                                    if (File.Exists(full))
                                    {
                                        File.Delete(full);
                                        D("Fusión: borrado local por eliminación en servidor: " + rel);
                                    }
                                    estadoLocal.Remove(rel);
                                }
                            }

                            int doneSync = 0;
                            int totalSync = paraBajar.Count;
                            long totalSyncBytes = 0;
                            foreach (FileEntry fe in paraBajar) totalSyncBytes += fe.Size;
                            long bajadosBytes = 0;
                            foreach (FileEntry fe in paraBajar)
                            {
                                doneSync++;
                                string full = Path.Combine(local, fe.Rel);
                                string padre = Path.GetDirectoryName(full);
                                if (!string.IsNullOrEmpty(padre)) Directory.CreateDirectory(padre);

                                bool sobrescribir = true;
                                string hashPublicado;
                                if (File.Exists(full) && estadoLocal.TryGetValue(fe.Rel, out hashPublicado))
                                {
                                    string hashActual = P2P.Util.Sha256File(full);
                                    if (hashActual != hashPublicado)
                                    {
                                        DateTime fechaLocal = File.GetLastWriteTimeUtc(full);
                                        DateTime fechaServer = DateTime.UtcNow;
                                        if (fechaLocal > fechaServer)
                                        {
                                            sobrescribir = false;
                                            D("Fusión: se mantiene cambio local más reciente: " + fe.Rel);
                                        }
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
                                            // progreso real por chunk
                                            SetProgressBytes(bajadosBytes + (fe2.Size - left), totalSyncBytes, doneSync, totalSync, "Fusión: descargando " + fe.Rel);
                                        }
                                    }
                                    if (P2P.Util.Sha256File(tmp) == fe2.Hash)
                                    {
                                        if (File.Exists(full)) File.Delete(full);
                                        File.Move(tmp, full);
                                        bajadosBytes += fe2.Size;
                                    }
                                    else File.Delete(tmp);
                                }
                                c.WriteLine("OK");
                            }
                            c.WriteLine("BYE");
                        }

                        GuardarEstadoLocal(publicar: false, local: local);
                        ActualizarPantallas(local);
                    }
                    catch (Exception ex)
                    {
                        SetStatus("Error fusión: " + ex.Message);
                        D("Fusión error: " + ex.Message);
                    }
                    finally { SetBusy(false); }
                });
                t.IsBackground = true;
                t.Start();
            }

            // Envía un archivo al servidor y devuelve true solo si el servidor
            // confirmó con OK (un FAIL o una desconexión cuentan como fallo).
            // onBytes (opcional): bytes enviados de este archivo, para el progreso.
            bool EnviarArchivo(Conn c, FileEntry e, string local, Action<long> onBytes)
            {
                string full = Path.Combine(local, e.Rel);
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
                        if (onBytes != null) onBytes(e.Size - left);
                    }
                }
                c.Flush();
                string resp = c.ReadLine();
                return resp != null && resp.StartsWith("OK");
            }

            bool EnviarArchivo(Conn c, FileEntry e, string local)
            {
                return EnviarArchivo(c, e, local, null);
            }

            // ---------- PUBLICAR (manual) ----------
            // Publica los cambios locales al servidor. Lo usa el botón Publicar
            // y también cuando el servidor pide los cambios (PULL_REQUESTED).
            // silentVacio=true: no muestra cuadro si no hay nada que publicar.
            int PublicarCore(string local, bool silentVacio)
            {
                P2P.Util.InvalidarManifestCache(local);
                SetStatus("Analizando archivos pendientes...");
                List<FileEntry> pendientes = CalcularPendientesLocal(local);
                D("Publicar: pendientes = " + pendientes.Count);
                if (pendientes.Count == 0)
                {
                    SetStatus("No hay cambios pendientes para publicar.");
                    if (!silentVacio) Msg("No hay cambios pendientes para publicar.", MessageBoxIcon.Information);
                    return 0;
                }

                int done = 0, fallados = 0;
                long totalBytes = 0;
                foreach (FileEntry e in pendientes) if (e.Hash != "DELETED") totalBytes += e.Size;
                long sentBytes = 0;
                using (Conn c = Connect())
                {
                    int total = pendientes.Count;
                    int i = 0;
                    foreach (FileEntry e in pendientes)
                    {
                        i++;
                        D("Publicar (" + i + "/" + total + "): " + e.Rel);
                        bool ok = false;
                        long fileBytes = 0;
                        try
                        {
                            if (e.Hash == "DELETED")
                            {
                                // Archivo borrado localmente: se avisa al servidor
                                c.WriteLine("DEL|" + e.Rel);
                                string rDel = c.ReadLine();
                                ok = rDel != null && rDel.StartsWith("OK");
                            }
                            else
                            {
                                // Progreso REAL por bytes (se actualiza por chunk)
                                FileEntry ef = e;
                                ok = EnviarArchivo(c, e, local, delegate(long b)
                                {
                                    SetProgressBytes(sentBytes + b, totalBytes, done, total, "Publicando " + ef.Rel);
                                });
                                if (ok) fileBytes = e.Size;
                            }
                            if (ok) { done++; sentBytes += fileBytes; ActualizarEstadoUnoLocal(local, e.Rel, e.Hash == "DELETED" ? null : e.Hash); D("Confirmado por el servidor: " + e.Rel); }
                            else { fallados++; D("El servidor NO confirmó: " + e.Rel); }
                        }
                        catch { fallados++; D("Error al enviar: " + e.Rel); }
                    }
                    try { c.WriteLine("BYE"); } catch { }
                }
                SetProgressBytes(totalBytes, totalBytes, done, pendientes.Count, "Publicación completada");
                P2P.Util.InvalidarManifestCache(local);
                ActualizarPantallas(local);
                string resumen = "Publicado: " + done + " archivo(s)" + (fallados > 0 ? " | Fallidos: " + fallados : "");
                SetStatus(resumen);
                D(resumen);
                if (!silentVacio)
                {
                    if (fallados > 0) Msg(resumen + "\n\nLos archivos fallidos seguirán como pendientes y se reintentarán en la próxima publicación.", fallados == done ? MessageBoxIcon.Warning : MessageBoxIcon.Error);
                    else Msg("Publicado: " + done + " archivo(s) al servidor.", MessageBoxIcon.Information);
                }
                return done;
            }

            // Actualiza una sola entrada en .p2pstate local (para marcar como
            // publicado solo lo que el servidor confirmó).
            void ActualizarEstadoUnoLocal(string local, string rel, string hash)
            {
                try
                {
                    string statePath = Path.Combine(local, ".p2pstate");
                    Dictionary<string, string> estado = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    if (File.Exists(statePath))
                    {
                        foreach (string ln in File.ReadAllLines(statePath))
                        {
                            int p = ln.IndexOf('|');
                            if (p > 0) estado[ln.Substring(0, p)] = ln.Substring(p + 1);
                        }
                    }
                    if (hash == null) estado.Remove(rel);
                    else estado[rel] = hash;
                    StringBuilder sb = new StringBuilder();
                    List<string> keys = new List<string>(estado.Keys);
                    keys.Sort(StringComparer.OrdinalIgnoreCase);
                    foreach (string k in keys) sb.AppendLine(k + "|" + estado[k]);
                    File.WriteAllText(statePath, sb.ToString(), new UTF8Encoding(false));
                }
                catch { }
            }

            void Publicar()
            {
                if (busy) { SetStatus("Otra operación en curso, espera a que termine..."); return; }
                SaveConfig();
                string local = txtFolder.Text.Trim();
                if (!Directory.Exists(local)) { Msg("La carpeta local no existe.\n" + local, MessageBoxIcon.Warning); return; }

                SetBusy(true);
                SetStatus("Publicando cambios locales al servidor...");
                Thread t = new Thread(delegate()
                {
                    try { PublicarCore(local, false); }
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

            // ---------- SINCRONIZAR (manual): traer del server ----------
            void Sincronizar()
            {
                if (busy) { SetStatus("Otra operación en curso, espera a que termine..."); return; }
                SaveConfig();
                string local = txtFolder.Text.Trim();
                if (!Directory.Exists(local)) { Msg("La carpeta local no existe.\n" + local, MessageBoxIcon.Warning); return; }

                SetBusy(true);
                SetStatus("Sincronizando desde servidor...");
                Thread t = new Thread(delegate()
                {
                    try
                    {
                        int bajados = 0;
                        long bajadosBytes = 0;
                        using (Conn c = Connect())
                        {
                            c.WriteLine("MANIFEST ");
                            Dictionary<string, FileEntry> servidor = new Dictionary<string, FileEntry>(StringComparer.OrdinalIgnoreCase);
                            string linea = c.ReadLine();
                            while (linea != null && linea != "END")
                            {
                                if (linea.StartsWith("M|"))
                                {
                                    FileEntry e = FileEntry.FromLine(linea.Substring(2));
                                    if (e != null) servidor[e.Rel] = e;
                                }
                                linea = c.ReadLine();
                            }

                            Dictionary<string, string> estadoLocal = CargarEstadoLocal(local);
                            List<FileEntry> paraBajar = new List<FileEntry>();
                            foreach (var kv in servidor)
                            {
                                string rel = kv.Key;
                                FileEntry fe = kv.Value;
                                string hashLocal;
                                if (!estadoLocal.TryGetValue(rel, out hashLocal) || hashLocal != fe.Hash)
                                {
                                    paraBajar.Add(fe);
                                }
                            }

                            foreach (var kv in estadoLocal)
                            {
                                string rel = kv.Key;
                                if (!servidor.ContainsKey(rel))
                                {
                                    string full = Path.Combine(local, rel);
                                    if (File.Exists(full)) File.Delete(full);
                                    estadoLocal.Remove(rel);
                                }
                            }

                            int doneSync = 0;
                            int totalSync = paraBajar.Count;
                            long totalSyncBytes = 0;
                            foreach (FileEntry fe in paraBajar) totalSyncBytes += fe.Size;
                            foreach (FileEntry fe in paraBajar)
                            {
                                doneSync++;
                                string full = Path.Combine(local, fe.Rel);
                                string padre = Path.GetDirectoryName(full);
                                if (!string.IsNullOrEmpty(padre)) Directory.CreateDirectory(padre);

                                bool sobrescribir = true;
                                string hashPublicado;
                                if (File.Exists(full) && estadoLocal.TryGetValue(fe.Rel, out hashPublicado))
                                {
                                    string hashActual = P2P.Util.Sha256File(full);
                                    if (hashActual != hashPublicado)
                                    {
                                        DateTime fechaLocal = File.GetLastWriteTimeUtc(full);
                                        DateTime fechaServer = DateTime.UtcNow;
                                        if (fechaLocal > fechaServer) sobrescribir = false;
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
                                            // progreso real por chunk
                                            SetProgressBytes(bajadosBytes + (fe2.Size - left), totalSyncBytes, doneSync, totalSync, "Descargando " + fe.Rel);
                                        }
                                    }
                                    if (P2P.Util.Sha256File(tmp) == fe2.Hash)
                                    {
                                        if (File.Exists(full)) File.Delete(full);
                                        File.Move(tmp, full);
                                        bajados++;
                                        bajadosBytes += fe2.Size;
                                    }
                                    else File.Delete(tmp);
                                }
                                c.WriteLine("OK");
                            }
                            c.WriteLine("BYE");
                        }

                        GuardarEstadoLocal(publicar: false, local: local);
                        ActualizarPantallas(local);
                        SetStatus("Sincronizado: " + bajados + " archivo(s)" + (bajadosBytes > 0 ? " (" + Mb(bajadosBytes) + ")" : ""));
                        Msg("Sincronizado: " + bajados + " archivo(s) traídos del servidor.", MessageBoxIcon.Information);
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

            // ---------- Pendientes ----------
            List<FileEntry> CalcularPendientesLocal(string local)
            {
                List<FileEntry> resultado = new List<FileEntry>();
                if (!Directory.Exists(local)) return resultado;
                Dictionary<string, string> estado = CargarEstadoLocal(local);
                P2P.Util.Ignore.Load(local);
                List<FileEntry> actual = P2P.Util.BuildManifestCached(local, 30);
                P2P.FolderFilter filtro = new P2P.FolderFilter();
                filtro.Load(local);
                actual = filtro.Apply(actual);
                foreach (FileEntry e in actual)
                {
                    string hashGuardado;
                    if (!estado.TryGetValue(e.Rel, out hashGuardado) || hashGuardado != e.Hash)
                    {
                        resultado.Add(e);
                    }
                }
                foreach (var kv in estado)
                {
                    if (RutaIgnorada(kv.Key)) continue;   // rutas excluidas: ni se estatean
                    string full = Path.Combine(local, kv.Key);
                    if (!File.Exists(full))
                    {
                        resultado.Add(new FileEntry { Rel = kv.Key, Size = 0, Hash = "DELETED" });
                    }
                }
                return resultado;
            }

            Dictionary<string, string> CargarEstadoLocal(string local)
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

            void GuardarEstadoLocal(bool publicar, string local)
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
                    {
                        if (ae.Rel == k) { e = ae; break; }
                    }
                    if (e != null) sb.AppendLine(k + "|" + e.Hash);
                }
                File.WriteAllText(Path.Combine(local, ".p2pstate"), sb.ToString(), new UTF8Encoding(false));
            }

            int s_actualizarEnCurso;

            // Todo el trabajo (cálculo local + MANIFEST del servidor) corre en
            // un hilo de fondo y las listas se vuelcan a la UI en lotes (un
            // solo Invoke por cuadro, con tope de líneas). Solo hay una
            // actualización a la vez (Interlocked).
            void ActualizarPantallas(string local)
            {
                if (System.Threading.Interlocked.CompareExchange(ref s_actualizarEnCurso, 1, 0) != 0) return;
                Thread t = new Thread(delegate()
                {
                    try
                    {
                        // Pendientes locales
                        List<PendLinea> lineasLoc = new List<PendLinea>();
                        try
                        {
                            var pendLoc = CalcularPendientesLocal(local);
                            if (pendLoc.Count == 0)
                                lineasLoc.Add(new PendLinea { Texto = "Sin cambios pendientes: la carpeta está al día.", Color = Color.FromArgb(120, 170, 120) });
                            foreach (var e in pendLoc)
                            {
                                string colorTxt = e.Hash == "DELETED" ? "BORRADO: " : "MODIFICADO: ";
                                lineasLoc.Add(new PendLinea { Texto = colorTxt + e.Rel, Color = Color.FromArgb(255, 200, 120) });
                            }
                        }
                        catch { }
                        SetPendienteBox(txtPendienteLocal, lineasLoc);

                        // Pendientes del servidor (vía MANIFEST)
                        List<PendLinea> lineasSrv = new List<PendLinea>();
                        try
                        {
                            using (Conn c = Connect())
                            {
                                c.WriteLine("MANIFEST ");
                                Dictionary<string, FileEntry> servidor = new Dictionary<string, FileEntry>(StringComparer.OrdinalIgnoreCase);
                                string linea = c.ReadLine();
                                while (linea != null && linea != "END")
                                {
                                    if (linea.StartsWith("M|"))
                                    {
                                        FileEntry e = FileEntry.FromLine(linea.Substring(2));
                                        if (e != null) servidor[e.Rel] = e;
                                    }
                                    linea = c.ReadLine();
                                }
                                Dictionary<string, string> estadoLocal = CargarEstadoLocal(local);
                                foreach (var kv in servidor)
                                {
                                    string rel = kv.Key;
                                    FileEntry fe = kv.Value;
                                    string hashLocal;
                                    if (!estadoLocal.TryGetValue(rel, out hashLocal) || hashLocal != fe.Hash)
                                        lineasSrv.Add(new PendLinea { Texto = "NUEVO/MODIFICADO: " + rel, Color = Color.FromArgb(120, 220, 140) });
                                }
                                foreach (var kv in estadoLocal)
                                {
                                    if (RutaIgnorada(kv.Key)) continue;
                                    if (!servidor.ContainsKey(kv.Key))
                                        lineasSrv.Add(new PendLinea { Texto = "BORRADO en servidor: " + kv.Key, Color = Color.FromArgb(255, 120, 120) });
                                }
                            }
                        }
                        catch (Exception exSrv)
                        {
                            lineasSrv.Add(new PendLinea { Texto = "Servidor sin contactar: " + exSrv.Message, Color = Color.FromArgb(255, 150, 150) });
                        }
                        SetPendienteBox(txtPendienteServer, lineasSrv);
                    }
                    catch { }
                    finally { System.Threading.Interlocked.Exchange(ref s_actualizarEnCurso, 0); }
                });
                t.IsBackground = true;
                t.Start();
            }

            // ---------- Sync (modo automático simple, si no está en modo fusión) ----------
            int Sync(string local, string sub, bool interactive, bool deleteOnServer, Action<int, string> onProgress = null)
            {
                if (System.Threading.Interlocked.CompareExchange(ref s_syncActivo, 1, 0) != 0)
                {
                    Console.WriteLine("   [AVISO] Ya hay una sincronización en curso; se omite esta.");
                    return 0;
                }
                SetLuz("sync", Color.FromArgb(120, 220, 140));
                int r = 0;
                try { r = SyncInterno(local, sub, interactive, deleteOnServer, onProgress); }
                finally
                {
                    System.Threading.Interlocked.Exchange(ref s_syncActivo, 0);
                    SetLuz("sync", Color.FromArgb(90, 90, 90));
                }
                return r;
            }

            int SyncInterno(string local, string sub, bool interactive, bool deleteOnServer, Action<int, string> onProgress = null)
            {
                if (!Directory.Exists(local))
                {
                    Console.WriteLine("   [ERROR] No existe la carpeta local: " + local);
                    return 1;
                }
                SyncState state = P2P.SyncState.Load(local);
                List<FileEntry> localList = P2P.Util.BuildManifest(local);
                ReportSkipped();
                Dictionary<string, FileEntry> localMap = new Dictionary<string, FileEntry>(StringComparer.OrdinalIgnoreCase);
                foreach (FileEntry e in localList) localMap[e.Rel] = e;

                Conn c = Connect();
                try
                {
                }
                catch (Exception exConnect)
                {
                    int pend = 0;
                    foreach (FileEntry e in localList)
                    {
                        string h;
                        if (!state.Hashes.TryGetValue(e.Rel, out h) || h != e.Hash) pend++;
                    }
                    Console.WriteLine("   SIN CONEXION con el servidor.");
                    Console.WriteLine("   Motivo: " + exConnect.Message);
                    Console.WriteLine("   Puedes seguir trabajando en local.");
                    Console.WriteLine("   Cambios pendientes de subir: " + pend + " (se subirán al reconectar).");
                    return 2;
                }

                using (c)
                {
                    Dictionary<string, FileEntry> server = new Dictionary<string, FileEntry>(StringComparer.OrdinalIgnoreCase);
                    c.WriteLine("MANIFEST " + sub);
                    string line = c.ReadLine();
                    while (line != null && line != "END")
                    {
                        if (line.StartsWith("M|"))
                        {
                            FileEntry e = FileEntry.FromLine(line.Substring(2));
                            if (e != null) server[e.Rel] = e;
                        }
                        line = c.ReadLine();
                    }

                    List<FileEntry> toPush = new List<FileEntry>();
                    List<FileEntry> toPull = new List<FileEntry>();
                    List<string> conflictos = new List<string>();
                    List<string> borradosLocal = new List<string>();

                    foreach (FileEntry e in localList)
                    {
                        FileEntry sv;
                        if (!server.TryGetValue(e.Rel, out sv))
                        {
                            toPush.Add(e);
                        }
                        else if (e.Hash != sv.Hash)
                        {
                            toPush.Add(e);
                            toPull.Add(sv);
                            conflictos.Add(e.Rel);
                        }
                    }

                    foreach (var kv in server)
                    {
                        string rel = kv.Key;
                        if (!localMap.ContainsKey(rel))
                        {
                            toPull.Add(kv.Value);
                        }
                    }

                    foreach (var kv in state.Hashes)
                    {
                        string rel = kv.Key;
                        if (!localMap.ContainsKey(rel))
                        {
                            borradosLocal.Add(rel);
                        }
                    }

                    foreach (FileEntry e in toPush)
                    {
                        EnviarArchivo(c, e, local);
                    }

                    foreach (FileEntry e in toPull)
                    {
                        c.WriteLine("GET|" + e.Rel);
                        string resp = c.ReadLine();
                        if (resp == null || !resp.StartsWith("F|")) continue;
                        FileEntry fe2 = FileEntry.FromLine(resp.Substring(2));
                        string full = Path.Combine(local, e.Rel);
                        string padre = Path.GetDirectoryName(full);
                        if (!string.IsNullOrEmpty(padre)) Directory.CreateDirectory(padre);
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
                        c.WriteLine("OK");
                    }

                    foreach (string rel in borradosLocal)
                    {
                        c.WriteLine("DEL|" + rel);
                        string resp = c.ReadLine();
                    }

                    c.WriteLine("BYE");
                }

                GuardarEstadoLocal(publicar: true, local: local);
                ActualizarPantallas(local);
                return 0;
            }

            void ReportSkipped()
            {
                if (P2P.Util.Skipped.Count == 0) return;
                Console.WriteLine("   [AVISO] " + P2P.Util.Skipped.Count + " ruta(s) sin permiso de lectura (se omiten):");
                int n = 0;
                foreach (string s in P2P.Util.Skipped)
                {
                    if (n++ >= 5) { Console.WriteLine("           ..."); break; }
                    Console.WriteLine("           " + s);
                }
            }

            void SaveConfig()
            {
                Cfg.ServerIp = txtIp.Text.Trim();
                Cfg.Code = txtCode.Text.Trim();
                Cfg.LocalFolder = txtFolder.Text.Trim();
                Cfg.RemoteSub = "";
                Cfg.Save(CfgPath);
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
                        btnConectar.Enabled = !b;
                        // Si una conexión pidió empezar el sondeo mientras había
                        // una operación en curso, arrancarlo al terminar.
                        if (!b && wantWatch && !watching) { wantWatch = false; try { StartWatch(); } catch { } }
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
                        progress.Visible = true;
                        progress.Style = ProgressBarStyle.Continuous;
                        progress.Maximum = total;
                        progress.Value = done;
                        SetStatus(label + " (" + done + "/" + total + ")");
                    });
                }
                catch { }
            }

            // Progreso REAL por bytes: porcentaje + MB + archivos. Se llama desde
            // los bucles de transferencia (por chunk) y se limita a ~5
            // actualizaciones/segundo para no ahogar la UI.
            long s_lastProgMs;
            int s_lastProgPct = -1;

            void SetProgressBytes(long doneBytes, long totalBytes, int doneFiles, int totalFiles, string label)
            {
                try
                {
                    int pct = totalBytes > 0 ? (int)(doneBytes * 100 / totalBytes)
                            : (totalFiles > 0 ? doneFiles * 100 / totalFiles : 0);
                    if (pct < 0) pct = 0;
                    if (pct > 100) pct = 100;
                    long now = DateTime.Now.Ticks / TimeSpan.TicksPerMillisecond;
                    if (pct == s_lastProgPct && now - s_lastProgMs < 200) return;   // throttle
                    s_lastProgPct = pct;
                    s_lastProgMs = now;
                    int pctLocal = pct, df = doneFiles, tf = totalFiles;
                    long db = doneBytes, tb = totalBytes;
                    Invoke((MethodInvoker)delegate
                    {
                        progress.Visible = true;
                        progress.Style = ProgressBarStyle.Continuous;
                        progress.Maximum = 1000;
                        progress.Value = pctLocal * 10;
                        string extra = tb > 0 ? (" — " + Mb(db) + " de " + Mb(tb)) : "";
                        SetStatus(label + " — " + pctLocal + "%" + extra
                            + (tf > 0 ? (" (" + df + "/" + tf + " archivos)") : ""));
                    });
                }
                catch { }
            }

            static string Mb(long b) { return (b / 1048576.0).ToString("0.0") + " MB"; }

            static int s_syncActivo;

            // ---------- Bandeja ----------
        } // class CliForm
    } // class CliMain
} // namespace P2P