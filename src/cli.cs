// ==============================================================================
// P2PSync - CLIENTE (cli.exe) - VENTANA GUI
// - Carpeta local con la MISMA estructura que el servidor (PROYECTOS),
//   pero SOLO del proyecto que se está trabajando (no todos).
// - Detecta la carpeta raíz del servidor apenas se carga.
// - Diálogos de LISTO / ÉXITO también en este lado.
// ==============================================================================
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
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
            // Cualquier error queda registrado en cli-error.log (nunca muere en silencio)
            AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
            {
                try
                {
                    File.AppendAllText(logPath, "[" + DateTime.Now + "]\r\n" + (e.ExceptionObject == null ? "?" : e.ExceptionObject.ToString()) + "\r\n\r\n");
                }
                catch { }
            };
            Application.ThreadException += delegate(object s, ThreadExceptionEventArgs e)
            {
                try
                {
                    File.AppendAllText(logPath, "[" + DateTime.Now + "] (UI)\r\n" + e.Exception + "\r\n\r\n");
                    MessageBox.Show("Ocurrió un error (registrado en cli-error.log):\r\n\r\n" + e.Exception.Message,
                        "P2PSync", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                catch { }
            };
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
                MessageBox.Show("No se pudo iniciar P2PSync:\r\n\r\n" + ex.Message + "\r\n\r\nDetalle en: cli-error.log",
                    "P2PSync", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
        }
    }

    public class CliForm : Form
    {
        Config Cfg;
        string CfgPath;
        TextBox txtIp, txtCode, txtFolder;
        RichTextBox log;
        RichTextBox logFiles;
        ComboBox comboProject;
        CheckBox chkDelete, chkMount;
        Button btnBrowse, btnSave, btnSync, btnPending, btnWatch, btnDetect, btnMount, btnRepair, btnPause, btnDisconnect;
        ProgressBar progress;
        Label lblStatus;
        Label lblLuzConn, lblLuzSync, lblLuzPend;
        bool busy, watching, pausado, wantWatch;
        NotifyIcon tray;
        bool reallyExit;
        static string LastShare = "P2PShare";
        static string LastHost = "";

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
                // Todo lo que se muestra en la ventana también se guarda en cli.log
                try
                {
                    StreamWriter fileLog = new StreamWriter(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "cli.log"), true);
                    fileLog.AutoFlush = true;
                    Console.SetOut(new TeeWriter(new RichLogWriter(log), fileLog));
                }
                catch { Console.SetOut(new RichLogWriter(log)); }
                // Acceso directo en el escritorio (se crea solo si falta)
                Sys.EnsureShortcut(Application.ExecutablePath, "P2PSync Cliente", "P2PSync - Sincronizar y montar el disco del servidor");
                // Si el disco ya está montado, el botón pasa a "Abrir disco"
                if (!string.IsNullOrEmpty(Cfg.Drive) && Directory.Exists(Cfg.Drive + ":\\"))
                    btnMount.Text = "Abrir disco";
                // Modo automático activado por defecto: se pide aqui y arranca
                // cuando DetectProjects libera el "busy" (SetBusy). Antes
                // StartWatch abortaba en silencio por esa condicion de carrera.
                wantWatch = Directory.Exists(txtFolder.Text);
                // Detectar la raíz del servidor apenas se abre
                if (!string.IsNullOrEmpty(Cfg.ServerIp) && !string.IsNullOrEmpty(Cfg.Code))
                    DetectProjects(false);
                else if (wantWatch) StartWatch();
            };
        }

        // ----------------------------------------------------------------------
        // Interfaz
        // ----------------------------------------------------------------------
        void BuildUi()
        {
            Text = "P2PSync - Cliente  (UI 2.0)";
            Width = 760;
            Height = 680;
            FormBorderStyle = FormBorderStyle.Sizable;
            MaximizeBox = true;
            MinimumSize = new Size(760, 640);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(18, 22, 30);
            ForeColor = Color.White;
            Font = new Font("Segoe UI", 9f);

            Label title = new Label();
            title.Text = "P2PSync · Cliente";
            title.Font = new Font("Segoe UI", 15f, FontStyle.Bold);
            title.ForeColor = Color.FromArgb(120, 220, 140);
            title.SetBounds(20, 15, 400, 35);
            Controls.Add(title);

            Controls.Add(MakeLabel("IP del servidor:", 20, 65, 120));
            txtIp = MakeText(Cfg.ServerIp, 150, 62, 160);
            Controls.Add(txtIp);
            Controls.Add(MakeLabel("Clave:", 330, 65, 60));
            txtCode = MakeText(Cfg.Code, 395, 62, 200);
            Controls.Add(txtCode);

            Controls.Add(MakeLabel("Carpeta local (PROYECTOS):", 20, 100, 130));
            txtFolder = MakeText(Cfg.LocalFolder, 150, 97, 460);
            Controls.Add(txtFolder);
            btnBrowse = MakeButton("...", 620, 97, 60);
            btnBrowse.Click += delegate
            {
                FolderBrowserDialog dlg = new FolderBrowserDialog();
                dlg.Description = "Elige la carpeta local base (ej: C:\\LOCAL\\PROYECTOS)";
                dlg.SelectedPath = txtFolder.Text;
                if (dlg.ShowDialog() == DialogResult.OK)
                {
                    txtFolder.Text = dlg.SelectedPath;
                    SaveConfig();
                    EnsureLocalFolders();
                }
            };
            Controls.Add(btnBrowse);

            Controls.Add(MakeLabel("Proyecto a sincronizar:", 20, 135, 130));
            comboProject = new ComboBox();
            comboProject.SetBounds(150, 132, 300, 24);
            comboProject.DropDownStyle = ComboBoxStyle.DropDown;
            comboProject.BackColor = Color.FromArgb(30, 36, 46);
            comboProject.ForeColor = Color.White;
            if (!string.IsNullOrEmpty(Cfg.RemoteSub)) comboProject.Items.Add(Cfg.RemoteSub);
            comboProject.Items.Add("(raíz completa)");
            comboProject.Text = string.IsNullOrEmpty(Cfg.RemoteSub) ? "(raíz completa)" : Cfg.RemoteSub;
            comboProject.TextChanged += delegate { UpdateLocalHint(); };
            Controls.Add(comboProject);

            btnDetect = MakeButton("Detectar del servidor", 460, 131, 220);
            btnDetect.Click += delegate { DetectProjects(true); };
            Controls.Add(btnDetect);

            // ---- Luces de estado (una sola fila, sin solapes) ----
            lblLuzConn = MakeLuz("Conexión", 20, 120);
            Controls.Add(lblLuzConn);
            lblLuzSync = MakeLuz("Sincronizando", 150, 150);
            Controls.Add(lblLuzSync);
            lblLuzPend = MakeLuz("Cambios pendientes", 310, 185);
            Controls.Add(lblLuzPend);

            chkDelete = new CheckBox();
            chkDelete.Text = "Propagar borrados";
            chkDelete.SetBounds(505, 166, 215, 22);
            chkDelete.ForeColor = Color.Silver;
            Controls.Add(chkDelete);

            // ---- Botones de sincronización ----
            btnSync = MakeButton("Sincronizar ahora", 20, 196, 150);
            btnSync.Click += delegate { RunSync(); };
            Controls.Add(btnSync);

            btnWatch = MakeButton("Modo automático", 180, 196, 150);
            btnWatch.Click += delegate
            {
                if (!watching) StartWatch();
                else { watching = false; wantWatch = false; btnWatch.Text = "Modo automático"; SetStatus("Modo automático detenido."); }
            };
            Controls.Add(btnWatch);

            btnPause = MakeButton("Pausar", 340, 196, 110);
            btnPause.Click += delegate
            {
                if (!pausado)
                {
                    pausado = true;
                    btnPause.Text = "Reanudar";
                    SetStatus("PAUSADO: la sincronización está en pausa. Pulsa 'Reanudar' para continuar.");
                }
                else
                {
                    pausado = false;
                    btnPause.Text = "Pausar";
                    SetStatus("Reanudado. Puedes sincronizar de nuevo.");
                }
            };
            Controls.Add(btnPause);

            btnDisconnect = MakeButton("Desconectar", 460, 196, 150);
            btnDisconnect.Click += delegate
            {
                watching = false;
                wantWatch = false;
                btnWatch.Text = "Modo automático";
                if (!string.IsNullOrEmpty(Cfg.Drive) && Directory.Exists(Cfg.Drive + ":\\"))
                {
                    string output;
                    Sys.Run("net.exe", "use " + Cfg.Drive + ": /delete /y", out output);
                    SetStatus("Desconectado: disco liberado y sincronización detenida.");
                    Console.WriteLine("   Desconectado: disco " + Cfg.Drive + ": liberado.");
                }
                else SetStatus("No hay disco montado; modo automático detenido.");
            };
            Controls.Add(btnDisconnect);

            // ---- Disco ----
            btnMount = MakeButton("Montar / Abrir", 20, 232, 140);
            btnMount.Click += delegate
            {
                if (!string.IsNullOrEmpty(Cfg.Drive) && Directory.Exists(Cfg.Drive + ":\\"))
                {
                    try { System.Diagnostics.Process.Start("explorer.exe", Cfg.Drive + ":\\"); }
                    catch { }
                }
                else MountDrive(true, false);
            };
            Controls.Add(btnMount);

            btnRepair = MakeButton("Reparar disco", 170, 232, 140);
            btnRepair.Click += delegate { MountDrive(true, true); };
            Controls.Add(btnRepair);

            lblStatus = new Label();
            lblStatus.Text = "Listo.";
            lblStatus.ForeColor = Color.FromArgb(120, 220, 140);
            lblStatus.SetBounds(20, 264, 700, 22);
            Controls.Add(lblStatus);

            progress = new ProgressBar();
            progress.SetBounds(20, 288, 700, 16);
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
            log.SetBounds(20, 308, 700, 170);
            log.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            Controls.Add(log);

            Label lblFiles = new Label();
            lblFiles.Text = "ARCHIVOS SINCRONIZÁNDOSE (↑ sube al servidor · ↓ baja a esta PC):";
            lblFiles.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
            lblFiles.ForeColor = Color.Silver;
            lblFiles.SetBounds(20, 484, 600, 18);
            Controls.Add(lblFiles);

            logFiles = new RichTextBox();
            logFiles.ReadOnly = true;
            logFiles.WordWrap = false;
            logFiles.ScrollBars = RichTextBoxScrollBars.Both;
            logFiles.BackColor = Color.FromArgb(10, 12, 16);
            logFiles.ForeColor = Color.FromArgb(140, 230, 170);
            logFiles.Font = new Font("Consolas", 8.5f);
            logFiles.SetBounds(20, 506, 700, 110);
            logFiles.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            Controls.Add(logFiles);

            SetupTray();
            FormClosing += delegate(object s, FormClosingEventArgs e)
            {
                SaveConfig();
                // Al cerrar la ventana NO se corta la conexión: queda en segundo plano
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
            tray.Text = "P2PSync - Cliente (segundo plano)";
            tray.Visible = true;
            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Items.Add("Abrir ventana", null, delegate
            {
                Show();
                WindowState = FormWindowState.Normal;
                Activate();
            });
            menu.Items.Add("Salir (cerrar cliente)", null, delegate
            {
                reallyExit = true;
                watching = false;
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

        void HideToTray()
        {
            Hide();
            // Aviso en bandeja: globo del sistema + tarjeta propia (el globo
            // puede ser descartado en silencio por los ajustes de Windows).
            try
            {
                tray.BalloonTipTitle = "P2PSync Cliente";
                tray.BalloonTipText = "Sigue funcionando en segundo plano (la sincronización no se corta). Clic derecho en el ícono para abrir o salir.";
                tray.BalloonTipIcon = ToolTipIcon.Info;
                tray.Visible = true;
                tray.ShowBalloonTip(4000);
            }
            catch { }
            ShowTrayToast();
            try { Console.WriteLine("   [AVISO] Ventana cerrada: el cliente sigue funcionando en segundo plano (bandeja)."); } catch { }
        }

        void ShowTrayToast()
        {
            try
            {
                Form toast = new Form();
                toast.FormBorderStyle = FormBorderStyle.None;
                toast.ShowInTaskbar = false;
                toast.TopMost = true;
                toast.StartPosition = FormStartPosition.Manual;
                toast.BackColor = Color.FromArgb(18, 22, 30);
                toast.Size = new Size(360, 86);
                Rectangle work = Screen.PrimaryScreen.WorkingArea;
                toast.Location = new Point(work.Right - toast.Width - 12, work.Bottom - toast.Height - 12);
                Label t1 = new Label();
                t1.Text = "P2PSync Cliente - segundo plano";
                t1.Font = new Font("Segoe UI", 10f, FontStyle.Bold);
                t1.ForeColor = Color.FromArgb(120, 220, 140);
                t1.SetBounds(14, 10, 332, 20);
                toast.Controls.Add(t1);
                Label t2 = new Label();
                t2.Text = "Sigue funcionando: la sincronización no se corta.\r\nClic derecho en el ícono de la bandeja para abrir o salir.";
                t2.ForeColor = Color.White;
                t2.SetBounds(14, 34, 332, 42);
                toast.Controls.Add(t2);
                toast.Paint += delegate(object s, PaintEventArgs pe)
                {
                    using (Pen pen = new Pen(Color.FromArgb(120, 220, 140), 2f))
                        pe.Graphics.DrawRectangle(pen, 1, 1, toast.Width - 3, toast.Height - 3);
                };
                System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
                timer.Interval = 5000;
                timer.Tick += delegate { timer.Stop(); try { toast.Close(); } catch { } };
                toast.Disposed += delegate { timer.Dispose(); };
                toast.Click += delegate { try { toast.Close(); } catch { } };
                t1.Click += delegate { try { toast.Close(); } catch { } };
                t2.Click += delegate { try { toast.Close(); } catch { } };
                timer.Start();
                toast.Show();
            }
            catch { }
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

        void SetStatus(string s)
        {
            try
            {
                if (lblStatus.IsHandleCreated) lblStatus.Invoke((MethodInvoker)delegate { lblStatus.Text = s; });
            }
            catch { }
        }

        // Estado visible: CONECTADO / SINCRONIZANDO xx% / RECONECTANDO / SIN CONEXION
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

        // Progreso REAL en porcentaje durante la sincronización
        void UpdateProgress(int pct, string txt)
        {
            try
            {
                Invoke((MethodInvoker)delegate
                {
                    progress.Style = ProgressBarStyle.Continuous;
                    progress.Maximum = 100;
                    progress.Value = Math.Max(0, Math.Min(100, pct));
                    lblStatus.Text = "SINCRONIZANDO " + pct + "%  -  " + txt;
                    lblStatus.ForeColor = Color.FromArgb(120, 200, 255);
                });
            }
            catch { }
        }
        Label MakeLuz(string nombre, int x, int w)
        {
            Label l = new Label();
            l.Text = "● " + nombre;
            l.SetBounds(x, 166, w, 20);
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
                    Label l = cual == "conn" ? lblLuzConn : cual == "sync" ? lblLuzSync : lblLuzPend;
                    if (l != null) l.ForeColor = color;
                });
            }
            catch { }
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

        void SetBusy(bool b)
        {
            busy = b;
            try
            {
                Invoke((MethodInvoker)delegate
                {
                    progress.Visible = b;
                    btnSync.Enabled = !b;

                    btnDetect.Enabled = !b;
                    if (!b && wantWatch && !watching) StartWatch();
                });
            }
            catch { }
        }

        // Los mensajes salen en la TERMINAL INTEGRADA (cuadro de log), no en ventanas
        void Msg(string text, MessageBoxIcon icon)
        {
            string tag = icon == MessageBoxIcon.Error ? "[ERROR] " : icon == MessageBoxIcon.Warning ? "[AVISO] " : "[OK] ";
            Console.WriteLine();
            Console.WriteLine("   " + tag + text.Replace("\r", "").Replace("\n", "\r\n   "));
            Console.WriteLine();
        }

        // Muestra qué carpeta local corresponde al proyecto elegido
        void UpdateLocalHint()
        {
            string baseFolder = txtFolder.Text.Trim();
            string project = comboProject.Text.Trim();
            if (baseFolder == "") return;
            string local = (project == "" || project == "(raíz completa)") ? baseFolder : Path.Combine(baseFolder, project);
            SetStatus("Carpeta local del proyecto: " + local);
        }

        // Crea la carpeta local del proyecto si no existe (con mensajes claros)
        void EnsureLocalFolders()
        {
            string baseFolder = txtFolder.Text.Trim();
            if (baseFolder == "") return;
            try
            {
                if (!Directory.Exists(baseFolder)) Directory.CreateDirectory(baseFolder);
                string project = comboProject.Text.Trim();
                if (project != "" && project != "(raíz completa)")
                {
                    string local = Path.Combine(baseFolder, project);
                    if (!Directory.Exists(local)) Directory.CreateDirectory(local);
                }
                SetStatus("Carpeta local lista: " + baseFolder);
            }
            catch (Exception ex)
            {
                SetStatus("No se pudo crear la carpeta: " + ex.Message);
                Msg("No se pudo crear la carpeta local:\n\n" + baseFolder + "\n\n" + ex.Message + "\n\nElige otra ubicación con '...'", MessageBoxIcon.Error);
            }
        }

        void SaveConfig()
        {
            Cfg.ServerIp = txtIp.Text.Trim();
            Cfg.Code = txtCode.Text.Trim();
            Cfg.LocalFolder = txtFolder.Text.Trim();
            Cfg.Save(CfgPath);
        }

        // ----------------------------------------------------------------------
        // Detectar la raíz y los proyectos del servidor
        // ----------------------------------------------------------------------
        void DetectProjects(bool showDialog)
        {
            if (busy) return;
            SaveConfig();
            if (string.IsNullOrEmpty(Cfg.ServerIp) || string.IsNullOrEmpty(Cfg.Code))
            {
                if (showDialog) Msg("Complete primero la IP del servidor y la clave.", MessageBoxIcon.Information);
                return;
            }
            SetBusy(true);
            SetStatus("Detectando la carpeta raíz del servidor...");
            Thread t = new Thread(delegate()
            {
                try
                {
                    using (Conn c = Connect())
                    {
                        c.WriteLine("LIST ");
                        string root = "?";
                        List<string> dirs = new List<string>();
                        string line = c.ReadLine();
                        while (line != null && line != "END")
                        {
                            if (line.StartsWith("ROOT|")) root = line.Substring(5).Replace('/', '\\');
                            else if (line.StartsWith("L|D|")) dirs.Add(line.Substring(4));
                            line = c.ReadLine();
                        }
                        try
                        {
                            Invoke((MethodInvoker)delegate
                            {
                                string prev = comboProject.Text;
                                comboProject.Items.Clear();
                                comboProject.Items.Add("(raíz completa)");
                                foreach (string d in dirs) comboProject.Items.Add(d);
                                if (prev != "" && comboProject.Items.Contains(prev)) comboProject.Text = prev;
                                else if (Cfg.RemoteSub != "" && comboProject.Items.Contains(Cfg.RemoteSub)) comboProject.Text = Cfg.RemoteSub;
                                else comboProject.SelectedIndex = 0;
                                lblStatus.Text = "Servidor detectado ✔  Raíz: " + root + "  (" + dirs.Count + " proyectos)";
                                SetLuz("conn", Color.FromArgb(120, 220, 140));
                            });
                        }
                        catch { }
                        if (showDialog) Msg("Servidor detectado ✔\n\nRaíz: " + root + "\nProyectos encontrados: " + dirs.Count, MessageBoxIcon.Information);
                    }
                }
                catch (Exception ex)
                {
                    SetLuz("conn", Color.FromArgb(255, 110, 110));
                    SetStatus("Sin conexión con el servidor (" + ex.Message + ")");
                    if (showDialog) Msg("No se pudo conectar con el servidor.\n\n" + ex.Message + "\n\nPuedes seguir trabajando en local.", MessageBoxIcon.Warning);
                }
                finally { SetBusy(false); }
            });
            t.IsBackground = true;
            t.Start();
        }

        // ----------------------------------------------------------------------
        // Operaciones en segundo plano
        // ----------------------------------------------------------------------
        void RunSync()
        {
            if (pausado) { SetStatus("En pausa: pulsa Reanudar para sincronizar."); return; }
            if (busy) return;
            SaveConfig();
            string baseFolder = txtFolder.Text.Trim();
            if (string.IsNullOrEmpty(baseFolder))
            {
                Msg("Falta la carpeta local (PROYECTOS).", MessageBoxIcon.Warning);
                return;
            }
            string project = comboProject.Text.Trim();
            string local, sub;
            if (project == "" || project == "(raíz completa)")
            {
                local = baseFolder; sub = "";
            }
            else
            {
                local = Path.Combine(baseFolder, project); sub = project;
            }
            if (!Directory.Exists(local))
            {
                try { Directory.CreateDirectory(local); }
                catch (Exception exCreate)
                {
                    Msg("No se pudo crear la carpeta local:\n\n" + local + "\n\n" + exCreate.Message + "\n\nElige otra ubicación con '...'", MessageBoxIcon.Error);
                    return;
                }
            }
            Cfg.LocalFolder = baseFolder;
            Cfg.RemoteSub = sub;
            Cfg.Save(CfgPath);

            bool del = chkDelete.Checked;
            if (del)
            {
                if (MessageBox.Show("Se propagarán los borrados locales al servidor.\n¿Continuar?", "Confirmar", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            }
            SetBusy(true);
            try { progress.Style = ProgressBarStyle.Continuous; progress.Value = 0; } catch { }
            SetStatus("Sincronizando '" + (sub == "" ? "(raíz)" : sub) + "' ...");
            Thread t = new Thread(delegate()
            {
                try
                {
                    int r = Sync(local, sub, false, del, UpdateProgress);
                    if (r == 2)
                    {
                        Estado("Tienes cambios pendientes - sin conexion; se subiran al reconectar", Color.FromArgb(255, 200, 90));
                        Msg("Sin conexión con el servidor.\n\nPuedes seguir editando en local: todo lo pendiente se subirá al reconectar.", MessageBoxIcon.Warning);
                    }
                    else
                    {
                        SetStatus("Sincronización terminada ✔");
                        Msg("Sincronización completada ✔\n\nProyecto: " + (sub == "" ? "(raíz completa)" : sub) + "\nCarpeta local: " + local + "\n\nDetalle en la ventana.", MessageBoxIcon.Information);

                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine("   [ERROR] " + ex.Message);
                    SetStatus("Error: " + ex.Message);
                    Msg("Error durante la sincronización:\n" + ex.Message, MessageBoxIcon.Error);
                }
                finally { SetBusy(false); }
            });
            t.IsBackground = true;
            t.Start();
        }

        void RunPending()
        {
            if (busy) return;
            SaveConfig();
            string baseFolder = txtFolder.Text.Trim();
            string project = comboProject.Text.Trim();
            string local = (project == "" || project == "(raíz completa)") ? baseFolder : Path.Combine(baseFolder, project);
            if (!Directory.Exists(local))
            {
                Msg("La carpeta local no existe:\n" + local, MessageBoxIcon.Warning);
                return;
            }
            SetBusy(true);
            SetStatus("Revisando cambios pendientes (sin conexión)...");
            Thread t = new Thread(delegate()
            {
                try
                {
                    ShowPending(local);
                    SetStatus("Revisión terminada ✔");
                    Msg("Revisión de pendientes completada ✔\n\nDetalle en la ventana.", MessageBoxIcon.Information);
                }
                catch (Exception ex) { Console.WriteLine("   [ERROR] " + ex.Message); }
                finally { SetBusy(false); }
            });
            t.IsBackground = true;
            t.Start();
        }

        void StartWatch()
        {
            if (pausado) { SetStatus("En pausa: pulsa Reanudar primero."); return; }
            if (busy) { wantWatch = true; return; } // arranca cuando SetBusy(false) lo libere
            string baseFolder = txtFolder.Text.Trim();
            string project = comboProject.Text.Trim();
            string local = (project == "" || project == "(raíz completa)") ? baseFolder : Path.Combine(baseFolder, project);
            string sub = (project == "" || project == "(raíz completa)") ? "" : project;
            if (!Directory.Exists(local)) { Msg("La carpeta local no existe:\n" + local, MessageBoxIcon.Warning); return; }
            watching = true;
            btnWatch.Text = "Detener automático";
            SetStatus("Modo automático activo: reintenta cada 10 s al reconectar.");
            Thread t = new Thread(delegate()
            {
                while (watching)
                {
                    try
                    {
                        int r = Sync(local, sub, false, false, UpdateProgress);
                        if (r == 2) Estado("RECONECTANDO - sin servidor, reintentando cada 10 s...", Color.FromArgb(255, 200, 90));
                        else Estado("CONECTADO - sincronizado ✔", Color.FromArgb(120, 220, 140));
                    }
                    catch (Exception ex) { SetStatus("Error: " + ex.Message); }
                    Thread.Sleep(10000);
                }
            });
            t.IsBackground = true;
            t.Start();
        }

        // ----------------------------------------------------------------------
        // Conexión
        // ----------------------------------------------------------------------
        Conn Connect()
        {
            if (string.IsNullOrEmpty(Cfg.ServerIp)) throw new Exception("Falta la IP del servidor");
            if (string.IsNullOrEmpty(Cfg.Code)) throw new Exception("Falta la clave");
            TcpClient tcp = new TcpClient();
            try
            {
                // Conexión con tiempo de espera corto (5 s)
                IAsyncResult ar = tcp.BeginConnect(Cfg.ServerIp, Cfg.Port, null, null);
                if (!ar.AsyncWaitHandle.WaitOne(5000))
                {
                    tcp.Close();
                    throw new Exception("Tiempo de espera agotado conectando a " + Cfg.ServerIp + ":" + Cfg.Port + " - ¿Está encendida la otra PC y abierto server.exe?");
                }
                tcp.EndConnect(ar);
                SetLuz("conn", Color.FromArgb(120, 220, 140));
            }
            catch (SocketException se)
            {
                tcp.Close();
                SetLuz("conn", Color.FromArgb(255, 110, 110));
                if (se.SocketErrorCode == SocketError.ConnectionRefused)
                    throw new Exception("La PC " + Cfg.ServerIp + " responde pero server.exe NO está abierto (puerto " + Cfg.Port + " cerrado).");
                if (se.SocketErrorCode == SocketError.TimedOut)
                    throw new Exception("La PC " + Cfg.ServerIp + " no responde. Verifica la IP, que esté encendida y en la misma red.");
                throw new Exception("Error de red (" + se.SocketErrorCode + ") conectando a " + Cfg.ServerIp + ":" + Cfg.Port);
            }
            Conn c = new Conn(tcp);
            c.WriteLine("AUTH " + Cfg.Code);
            string resp = c.ReadLine();
            if (resp == null || !resp.StartsWith("OK"))
            {
                c.Dispose();
                throw new Exception("El servidor rechazó la clave");
            }
            foreach (string part in resp.Split('|'))
            {
                if (part.StartsWith("share=")) LastShare = part.Substring(6);
                else if (part.StartsWith("host=")) LastHost = part.Substring(5);
            }
            return c;
        }

        // ----------------------------------------------------------------------
        // Montar el servidor como DISCO (unidad de red) para entrar directo
        // ----------------------------------------------------------------------
        void MountDrive(bool openExplorer, bool repair)
        {
            if (busy) return;
            SaveConfig();
            SetBusy(true);
            SetStatus(repair ? "Reparando y montando el disco..." : "Montando el servidor como disco...");
            Thread t = new Thread(delegate()
            {
                try
                {
                    string outputLimpieza;
                    if (repair)
                    {
                        // Limpieza de sesiones y credenciales viejas del servidor
                        Sys.Run("net.exe", "use * /delete /y", out outputLimpieza);
                        if (!string.IsNullOrEmpty(Cfg.Drive)) Sys.Run("net.exe", "use " + Cfg.Drive + ": /delete /y", out outputLimpieza);
                        Sys.Run("cmdkey.exe", "/delete:" + Cfg.ServerIp, out outputLimpieza);
                    }
                    using (Conn c = Connect()) { }
                    string drive = Cfg.Drive;
                    if (string.IsNullOrEmpty(drive) || Directory.Exists(drive + ":\\"))
                    {
                        drive = null;
                        for (char ch = 'Z'; ch >= 'D'; ch--)
                        {
                            if (!Directory.Exists(ch + ":\\")) { drive = ch.ToString(); break; }
                        }
                    }
                    if (drive == null)
                    {
                        Msg("No hay letras de unidad libres.", MessageBoxIcon.Warning);
                        return;
                    }
                    // ¿Ya está montado y accesible? No hace falta volver a montar.
                    if (!repair && !string.IsNullOrEmpty(Cfg.Drive) && Directory.Exists(Cfg.Drive + ":\\"))
                    {
                        string outNet;
                        Sys.Run("net.exe", "use", out outNet);
                        if (outNet.IndexOf("\\\\" + Cfg.ServerIp + "\\" + LastShare, StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            try
                            {
                                Directory.GetFileSystemEntries(Cfg.Drive + ":\\");
                                SetStatus("Disco " + Cfg.Drive + ": ya montado ✔");
                                Console.WriteLine("   El disco " + Cfg.Drive + ": ya está montado y accesible.");
                                if (openExplorer) { try { System.Diagnostics.Process.Start("explorer.exe", Cfg.Drive + ":\\"); } catch { } }
                                return;
                            }
                            catch
                            {
                                Console.WriteLine("   [AVISO] El disco estaba montado pero sin acceso: se vuelve a montar...");
                                string outDel;
                                Sys.Run("net.exe", "use " + Cfg.Drive + ": /delete /y", out outDel);
                            }
                        }
                    }

                    string output = "";
                    int rc = 1;
                    // Hasta 3 intentos: limpia sesión anterior y monta
                    // (Windows solo permite UNA sesión por servidor -> error 1219)
                    for (int intento = 1; intento <= 3; intento++)
                    {
                        Sys.Run("net.exe", "use " + drive + ": /delete /y", out output);
                        Sys.Run("net.exe", "use \\\\" + Cfg.ServerIp + " /delete /y", out output);
                        Sys.Run("cmdkey.exe", "/delete:" + Cfg.ServerIp, out output);
                        rc = Sys.Run("net.exe", "use " + drive + ": \\\\" + Cfg.ServerIp + "\\" + LastShare + " /user:" + LastHost + "\\p2psync " + Cfg.Code + " /persistent:yes", out output);
                        if (rc == 0) break;
                        Console.WriteLine("   [AVISO] Montaje falló (intento " + intento + "/3): " + output.Trim());
                        System.Threading.Thread.Sleep(2000);
                    }
                    if (rc != 0)
                    {
                        string motivo = output.Trim();
                        string ayuda = "";
                        if (motivo.Contains("68")) ayuda = "La conexión se cortó durante el montaje. Vuelve a intentarlo o pulsa 'Reparar disco'.";
                        else if (motivo.Contains("53")) ayuda = "No se encontró la ruta de red: la PC servidor debe estar encendida y con server.exe abierto.";
                        else if (motivo.Contains("67")) ayuda = "El recurso compartido no existe: en la PC servidor pulsa 'Compartir / Reparar'.";
                        else if (motivo.Contains("86") || motivo.Contains("1326")) ayuda = "Clave o usuario incorrectos: revisa la clave que muestra server.exe.";
                        else if (motivo.Contains("1219")) ayuda = "Hay otra sesión abierta con otro usuario: pulsa 'Reparar disco'.";
                        else if (motivo.Contains("5")) ayuda = "Acceso denegado: en la PC servidor pulsa 'Compartir / Reparar'.";
                        Msg("No se pudo montar el disco:\n" + motivo + (ayuda == "" ? "" : "\nSugerencia: " + ayuda), MessageBoxIcon.Error);
                        return;
                    }
                    // Verificar que realmente se pueda leer el contenido
                    try
                    {
                        string[] files = Directory.GetFileSystemEntries(drive + ":\\");
                    }
                    catch (Exception exAccess)
                    {
                        Msg("El disco se montó pero NO se puede acceder al contenido:\n\n" + exAccess.Message +
                            "\n\nSolución:\n1. Pulsa otra vez 'Reparar disco'\n2. Si sigue igual, en la PC servidor abre server.exe y pulsa 'Compartir / Reparar'",
                            MessageBoxIcon.Warning);
                        return;
                    }
                    Cfg.Drive = drive;
                    Cfg.Save(CfgPath);
                    SetStatus("Disco montado: " + drive + ": ✔");
                    try { Invoke((MethodInvoker)delegate { btnMount.Text = "Abrir disco"; }); } catch { }
                    Msg("Disco montado ✔\n\n" + drive + ": -> \\\\" + Cfg.ServerIp + "\\" + LastShare + "\n\nYa puedes abrirlo desde el Explorador (también las IAs y agentes).", MessageBoxIcon.Information);
                    if (openExplorer)
                    {
                        try { System.Diagnostics.Process.Start("explorer.exe", drive + ":\\"); } catch { }
                    }
                }
                catch (Exception ex)
                {
                    Msg("No se pudo montar el disco:\n\n" + ex.Message + "\n\n(Requiere que server.exe esté compartiendo la carpeta)", MessageBoxIcon.Error);
                }
                finally { SetBusy(false); }
            });
            t.IsBackground = true;
            t.Start();
        }

        // ----------------------------------------------------------------------
        // pending
        // ----------------------------------------------------------------------
        void ShowPending(string local)
        {
            SyncState state = SyncState.Load(local);
            List<FileEntry> manifest = Util.BuildManifest(local);
            ReportSkipped();
            HashSet<string> present = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int changed = 0, added = 0;
            foreach (FileEntry e in manifest)
            {
                present.Add(e.Rel);
                string h;
                if (!state.Hashes.TryGetValue(e.Rel, out h)) { added++; Console.WriteLine("   NUEVO     : " + e.Rel); }
                else if (h != e.Hash) { changed++; Console.WriteLine("   MODIFICADO: " + e.Rel); }
            }
            int deleted = 0;
            foreach (string rel in state.Hashes.Keys)
            {
                if (!present.Contains(rel)) { deleted++; Console.WriteLine("   BORRADO   : " + rel); }
            }
            Console.WriteLine();
            Console.WriteLine("   Pendientes: " + added + " nuevos, " + changed + " modificados, " + deleted + " borrados.");
            if (added + changed == 0 && deleted == 0) Console.WriteLine("   Todo sincronizado. ✔");
        }

        static void ReportSkipped()
        {
            if (Util.Skipped.Count == 0) return;
            Console.WriteLine("   [AVISO] " + Util.Skipped.Count + " ruta(s) sin permiso de lectura (se omiten, no se tocan):");
            int n = 0;
            foreach (string s in Util.Skipped)
            {
                if (n++ >= 5) { Console.WriteLine("           ..."); break; }
                Console.WriteLine("           " + s);
            }
        }

        // ----------------------------------------------------------------------
        // Fusión: trae la versión del servidor de los archivos en conflicto,
        // la une con la local y actualiza la entrada de push con el resultado.
        // ----------------------------------------------------------------------
        void ResolveConflicts(Conn conn, string local, string sub, List<string> rels, List<FileEntry> toPush)
        {
            Console.WriteLine();
            Console.WriteLine("   FUSIONANDO " + rels.Count + " archivo(s) editados en ambas PCs...");
            conn.WriteLine("PULL " + sub);
            List<FileEntry> serverList = new List<FileEntry>();
            string line = conn.ReadLine();
            while (line != null && line != "END")
            {
                if (line.StartsWith("M|"))
                {
                    FileEntry e = FileEntry.FromLine(line.Substring(2));
                    if (e != null) serverList.Add(e);
                }
                line = conn.ReadLine();
            }
            HashSet<string> want = new HashSet<string>(rels, StringComparer.OrdinalIgnoreCase);
            string tmpDir = Path.Combine(Path.GetTempPath(), "p2psync-merge-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmpDir);
            Dictionary<string, string> serverCopies = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            conn.WriteLine("SYNC");
            byte[] buf = new byte[81920];
            foreach (FileEntry e in serverList)
            {
                if (!want.Contains(e.Rel)) { conn.WriteLine("SKIP|" + e.Rel); continue; }
                conn.WriteLine("GET|" + e.Rel);
                string hdr = conn.ReadLine();
                if (hdr == null || !hdr.StartsWith("F|")) continue;
                FileEntry fe = FileEntry.FromLine(hdr.Substring(2));
                string tmp = Path.Combine(tmpDir, fe.Rel.Replace('\\', '_').Replace('/', '_'));
                using (FileStream fs = new FileStream(tmp, FileMode.Create, FileAccess.Write))
                {
                    long left = fe.Size;
                    while (left > 0)
                    {
                        int chunk = (int)Math.Min(buf.Length, left);
                        conn.ReadExact(buf, chunk);
                        fs.Write(buf, 0, chunk);
                        left -= chunk;
                    }
                }
                if (Util.Sha256File(tmp) == fe.Hash)
                {
                    conn.WriteLine("OK|" + fe.Rel);
                    serverCopies[fe.Rel] = tmp;
                }
                else conn.WriteLine("FAIL|" + fe.Rel);
            }
            conn.WriteLine("DONE");

            foreach (string rel in rels)
            {
                string full = Path.Combine(local, rel);
                string srvTmp;
                if (!serverCopies.TryGetValue(rel, out srvTmp) || !File.Exists(full))
                {
                    Console.WriteLine("   [AVISO] No se pudo fusionar (sin copia del servidor): " + rel);
                    continue;
                }
                string localText, serverText;
                bool lbom, sbom;
                if (Merge.TryReadText(full, out localText, out lbom) && Merge.TryReadText(srvTmp, out serverText, out sbom))
                {
                    bool conflictosMarcados;
                    string merged = Merge.MergeText(localText, serverText, out conflictosMarcados);
                    Merge.WriteText(full, merged, lbom);
                    Console.WriteLine("   ~ FUSIONADO: " + rel + (conflictosMarcados ? "  (con marcas <<<<<<< donde ambos editaron lo mismo)" : ""));
                }
                else
                {
                    string alt = full + ".server-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
                    File.Copy(srvTmp, alt, true);
                    Console.WriteLine("   [AVISO] Archivo binario distinto: se conserva el local y la versión del servidor quedó como " + Path.GetFileName(alt));
                }
                // Actualizar la entrada de push con el contenido final
                FileInfo fi = new FileInfo(full);
                string newHash = Util.Sha256File(full);
                foreach (FileEntry e in toPush)
                {
                    if (string.Equals(e.Rel, rel, StringComparison.OrdinalIgnoreCase)) { e.Hash = newHash; e.Size = fi.Length; }
                }
            }
            try { Directory.Delete(tmpDir, true); } catch { }
        }

        // ----------------------------------------------------------------------
        // sync: push de pendientes + pull de cambios del servidor
        // ----------------------------------------------------------------------
        // Solo UNA sincronización a la vez (evita que el modo automático y una
        // manual choquen entre sí y el servidor resetee la conexión).
        static int s_syncActivo;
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
            if (r == 2)
            {
                SetLuz("conn", Color.FromArgb(255, 110, 110));
                SetLuz("pend", Color.FromArgb(255, 200, 90));
            }
            else if (r == 0)
            {
                SetLuz("conn", Color.FromArgb(120, 220, 140));
                SetLuz("pend", Color.FromArgb(90, 90, 90));
            }
            else { SetLuz("pend", Color.FromArgb(255, 200, 90)); }
            return r;
        }
        int SyncInterno(string local, string sub, bool interactive, bool deleteOnServer, Action<int, string> onProgress = null)
        {
            if (!Directory.Exists(local))
            {
                Console.WriteLine("   [ERROR] No existe la carpeta local: " + local);
                return 1;
            }
            SyncState state = SyncState.Load(local);
            List<FileEntry> localList = Util.BuildManifest(local);
            ReportSkipped();
            Dictionary<string, FileEntry> localMap = new Dictionary<string, FileEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (FileEntry e in localList) localMap[e.Rel] = e;

            Conn conn;
            try { conn = Connect(); }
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

            using (conn)
            {
                Dictionary<string, FileEntry> server = new Dictionary<string, FileEntry>(StringComparer.OrdinalIgnoreCase);
                conn.WriteLine("MANIFEST " + sub);
                string line = conn.ReadLine();
                while (line != null && line != "END")
                {
                    if (line.StartsWith("M|"))
                    {
                        FileEntry e = FileEntry.FromLine(line.Substring(2));
                        if (e != null) server[e.Rel] = e;
                    }
                    line = conn.ReadLine();
                }

                List<FileEntry> toPush = new List<FileEntry>();
                List<FileEntry> toPull = new List<FileEntry>();
                List<string> conflictos = new List<string>();
                List<string> borradosLocal = new List<string>();

                foreach (FileEntry e in localList)
                {
                    string sh, srv;
                    state.Hashes.TryGetValue(e.Rel, out sh);
                    FileEntry srvEntry;
                    server.TryGetValue(e.Rel, out srvEntry);
                    srv = srvEntry == null ? null : srvEntry.Hash;

                    if (sh == null)
                    {
                        if (srv == null) toPush.Add(e);
                        else if (srv == e.Hash) { }
                        else { toPush.Add(e); conflictos.Add(e.Rel); }
                    }
                    else if (e.Hash != sh)
                    {
                        if (srv == null || srv == sh) toPush.Add(e);
                        else if (srv == e.Hash) { }
                        else { toPush.Add(e); conflictos.Add(e.Rel); }
                    }
                    else
                    {
                        if (srv != null && srv != sh) toPull.Add(srvEntry);
                    }
                }

                foreach (KeyValuePair<string, FileEntry> kv in server)
                {
                    if (localMap.ContainsKey(kv.Key)) continue;
                    string sh;
                    if (state.Hashes.TryGetValue(kv.Key, out sh) && sh == kv.Value.Hash)
                    {
                        borradosLocal.Add(kv.Key);
                    }
                    else
                    {
                        toPull.Add(kv.Value);
                    }
                }

                long pushBytes = 0;
                foreach (FileEntry e in toPush) pushBytes += e.Size;
                long pullBytes = 0;
                foreach (FileEntry e in toPull) pullBytes += e.Size;

                Console.WriteLine();
                long totalBytes = pushBytes + pullBytes;
                long hechoBytes = 0;
                if (onProgress != null) onProgress(0, "Comparando archivos...");
                try { conn.WriteLine("PENDING " + (toPush.Count + borradosLocal.Count)); } catch { }                Console.WriteLine("   A SUBIR (push) : " + toPush.Count + " archivos (" + Util.Human(pushBytes) + ")");
                Console.WriteLine("   A TRAER (pull) : " + toPull.Count + " archivos (" + Util.Human(pullBytes) + ")");
                if (conflictos.Count > 0)
                    Console.WriteLine("   CONFLICTOS     : " + conflictos.Count + " (se conserva local; versión del servidor queda como .server-old)");
                if (borradosLocal.Count > 0)
                    Console.WriteLine("   BORRADOS LOCALES: " + borradosLocal.Count + " (el servidor aún los tiene)");

                if (toPush.Count == 0 && toPull.Count == 0)
                {
                    Console.WriteLine();
                    Console.WriteLine("   Todo sincronizado. ✔");
                    return 0;
                }

                if (interactive)
                {
                    Console.Write("   ¿Continuar? (s/n): ");
                    string ok = Console.ReadLine();
                    if (ok == null || ok.Trim().ToLowerInvariant() != "s") { Console.WriteLine("   Cancelado."); return 0; }
                }

                // ---------------- FUSIÓN DE CONFLICTOS ----------------
                // Si ambas PCs editaron el mismo archivo: se trae la versión del
                // servidor, se fusiona con la local y el resultado se sube.
                if (conflictos.Count > 0)
                {
                    ResolveConflicts(conn, local, sub, conflictos, toPush);
                }

                // ---------------- PUSH ----------------
                if (toPush.Count > 0)
                {
                    conn.WriteLine("PUSH " + sub);
                    string ready = conn.ReadLine();
                    if (ready != "READY")
                    {
                        Console.WriteLine("   [ERROR] El servidor no puede recibir archivos:");
                        if (ready != null && ready.StartsWith("ERR|")) Console.WriteLine("   " + ready.Substring(4));
                        else Console.WriteLine("   " + ready);
                        return 1;
                    }
                    int done = 0;
                    byte[] buf = new byte[81920];
                    foreach (FileEntry e in toPush)
                    {
                        conn.WriteLine("F|" + e.ToLine());
                        string full = Path.Combine(local, e.Rel);
                        using (FileStream fs = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                        {
                            long left = fs.Length;
                            while (left > 0)
                            {
                                int chunk = (int)Math.Min(buf.Length, left);
                                int n = fs.Read(buf, 0, chunk);
                                if (n <= 0) break;
                                conn.WriteBytes(buf, n);
                                left -= n;
                            }
                        }
                        conn.Flush();
                        string ack = conn.ReadLine();
                        if (ack != null && ack.StartsWith("OK|"))
                        {
                            done++;
                            state.Hashes[e.Rel] = e.Hash;
                            Console.WriteLine("   ^ " + e.Rel + " (" + Util.Human(e.Size) + ")");                            hechoBytes += e.Size;
                            LogFile("↑ Sube: " + e.Rel + " (" + Util.Human(e.Size) + ")");
                            if (onProgress != null) onProgress(totalBytes > 0 ? (int)(hechoBytes * 100 / totalBytes) : 0, "Subiendo " + e.Rel);
                        }
                        else Console.WriteLine("   [AVISO] Falló: " + e.Rel + " -> " + ack);
                    }
                    conn.WriteLine("DONE");
                    state.Save(local);
                    Console.WriteLine("   Push completado: " + done + "/" + toPush.Count);
                }

                // ---------------- PULL ----------------
                if (toPull.Count > 0 && !Util.CanWrite(local))
                {
                    Console.WriteLine();
                    Console.WriteLine("   [AVISO] La carpeta local es de SOLO LECTURA: no se pueden traer archivos.");
                    Console.WriteLine("   Solución: clic derecho - Propiedades - desmarcar 'Solo lectura'.");
                    toPull.Clear();
                }
                if (toPull.Count > 0)
                {
                    conn.WriteLine("PULL " + sub);
                    List<FileEntry> serverList = new List<FileEntry>();
                    line = conn.ReadLine();
                    while (line != null && line != "END")
                    {
                        if (line.StartsWith("M|"))
                        {
                            FileEntry e = FileEntry.FromLine(line.Substring(2));
                            if (e != null) serverList.Add(e);
                        }
                        line = conn.ReadLine();
                    }
                    Dictionary<string, FileEntry> want = new Dictionary<string, FileEntry>(StringComparer.OrdinalIgnoreCase);
                    foreach (FileEntry e in toPull) want[e.Rel] = e;

                    conn.WriteLine("SYNC");
                    byte[] buf = new byte[81920];
                    int got = 0;
                    foreach (FileEntry e in serverList)
                    {
                        if (!want.ContainsKey(e.Rel)) { conn.WriteLine("SKIP|" + e.Rel); continue; }
                        conn.WriteLine("GET|" + e.Rel);
                        string hdr = conn.ReadLine();
                        if (hdr == null || !hdr.StartsWith("F|")) continue;
                        FileEntry fe = FileEntry.FromLine(hdr.Substring(2));
                        string full = Path.Combine(local, fe.Rel);
                        string parent = Path.GetDirectoryName(full);
                        if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                        string tmp = full + ".part";
                        using (FileStream fs = new FileStream(tmp, FileMode.Create, FileAccess.Write))
                        {
                            long left = fe.Size;
                            while (left > 0)
                            {
                                int chunk = (int)Math.Min(buf.Length, left);
                                conn.ReadExact(buf, chunk);
                                fs.Write(buf, 0, chunk);
                                left -= chunk;
                            }
                        }
                        if (Util.Sha256File(tmp) == fe.Hash)
                        {
                            if (File.Exists(full)) File.Delete(full);
                            File.Move(tmp, full);
                            conn.WriteLine("OK|" + fe.Rel);
                            state.Hashes[fe.Rel] = fe.Hash;
                            got++;
                            Console.WriteLine("   v " + fe.Rel + " (" + Util.Human(fe.Size) + ")");                            hechoBytes += fe.Size;
                            LogFile("↓ Baja: " + fe.Rel + " (" + Util.Human(fe.Size) + ")");
                            if (onProgress != null) onProgress(totalBytes > 0 ? (int)(hechoBytes * 100 / totalBytes) : 0, "Trayendo " + fe.Rel);
                        }
                        else
                        {
                            File.Delete(tmp);
                            conn.WriteLine("FAIL|" + fe.Rel);
                        }
                    }
                    conn.WriteLine("DONE");
                    state.Save(local);
                    Console.WriteLine("   Pull completado: " + got + "/" + toPull.Count);
                }

                // ---------------- BORRADOS ----------------
                if (borradosLocal.Count > 0 && deleteOnServer)
                {
                    foreach (string rel in borradosLocal)
                    {
                        conn.WriteLine("DEL " + (sub == "" ? rel : sub + "\\" + rel));
                        string r = conn.ReadLine();
                        if (r == "OK")
                        {
                            state.Hashes.Remove(rel);
                            Console.WriteLine("   x " + rel + " (borrado en servidor)");
                        }
                    }
                    state.Save(local);
                }
                else if (borradosLocal.Count > 0)
                {
                    Console.WriteLine("   (Los borrados locales NO se propagan: marca 'Propagar borrados')");
                }

                Console.WriteLine();
                try { conn.WriteLine("PENDING 0"); } catch { }
                Console.WriteLine("   Sincronización terminada. ✔");
                return 0;
            }
        }
    }
}
