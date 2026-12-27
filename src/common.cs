// ==============================================================================
// P2PSync - Código común (server.exe y cli.exe)
// Modelo: copia LOCAL de trabajo + servidor. Sin conexión se sigue trabajando
// en local; al reconectar se envía todo lo pendiente (push) y se trae lo nuevo.
// ==============================================================================
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Drawing;
using System.Text;
using System.Windows.Forms;

namespace P2P
{
    // ----------------------------------------------------------------------
    // Filtro de carpetas (.p2psync-filters.txt en la raíz)
    // include=ProyectoA
    // exclude=_Backups
    // Si no hay archivo, se incluye todo.
    // ----------------------------------------------------------------------
    public class FolderFilter
    {
        HashSet<string> _include = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        HashSet<string> _exclude = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool _onlyInclude = false;
        bool _loaded = false;

        public void Load(string root)
        {
            _include.Clear(); _exclude.Clear(); _onlyInclude = false;
            try
            {
                if (string.IsNullOrEmpty(root)) return;
                string path = Path.Combine(root, ".p2psync-filters.txt");
                if (!File.Exists(path)) { _loaded = true; return; }
                foreach (string raw in File.ReadAllLines(path))
                {
                    string line = raw.Trim();
                    if (line == "" || line.StartsWith("//") || line.StartsWith("#")) continue;
                    int i = line.IndexOf('=');
                    if (i <= 0) continue;
                    string k = line.Substring(0, i).Trim().ToLower();
                    string v = line.Substring(i + 1).Trim();
                    if (k == "include") _include.Add(v);
                    else if (k == "exclude") _exclude.Add(v);
                    else if (k == "mode") _onlyInclude = v.ToLower() == "only" || v.ToLower() == "include";
                }
            }
            catch { }
            _loaded = true;
        }

        bool IsTopFolderIncluded(string rel)
        {
            if (string.IsNullOrEmpty(rel)) return true;
            int i = rel.IndexOf('/');
            string top = i > 0 ? rel.Substring(0, i) : rel;
            top = top.Split('\\')[0];
            if (_exclude.Contains(top)) return false;
            if (_onlyInclude && _include.Count > 0) return _include.Contains(top);
            return true;
        }

        public List<FileEntry> Apply(List<FileEntry> entries)
        {
            if (!_loaded) return entries;
            if (_include.Count == 0 && _exclude.Count == 0) return entries;
            List<FileEntry> outp = new List<FileEntry>();
            foreach (FileEntry e in entries)
                if (IsTopFolderIncluded(e.Rel)) outp.Add(e);
            return outp;
        }
    }

    // --------------------------------------------------------------------------
    // Configuración (clave=valor) guardada junto al .exe
    // --------------------------------------------------------------------------
    public class Config
    {
        public string Code = "";
        public string Folder = "";      // carpeta compartida en el servidor
        public string ShareName = "P2PShare";
        public int Port = 7878;
        public int UdpPort = 7879;
        public string ServerIp = "";
        public string LocalFolder = ""; // copia local de trabajo
        public string RemoteSub = "";   // subcarpeta del servidor asignada
        public string Drive = "";
        public bool AutoShare = true;   // compartir automáticamente al iniciar
        public bool AutoStart = true;   // iniciar con Windows

        // Ubicación fija de la configuración: %APPDATA%\P2PSync
        // (así se mantiene aunque el .exe se mueva de carpeta)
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

    // --------------------------------------------------------------------------
    // Entrada de manifiesto
    // --------------------------------------------------------------------------
    public class FileEntry
    {
        public string Rel;
        public long Size;
        public string Hash;

        public string ToLine() { return Rel + "|" + Size + "|" + Hash; }

        public static FileEntry FromLine(string line)
        {
            string[] p = line.Split('|');
            if (p.Length != 3) return null;
            FileEntry e = new FileEntry();
            e.Rel = p[0];
            long.TryParse(p[1], out e.Size);
            e.Hash = p[2];
            return e;
        }
    }

    // ----------------------------------------------------------------------
    // Ajusta la ventana al área de trabajo de la pantalla: escala toda la
    // interfaz si hace falta para que nada se corte en pantallas pequeñas,
    // y la centra para que quede siempre completa y visible.
    // ----------------------------------------------------------------------
    public static class UiFit
    {
        public static void Fit(Form form, int designW, int designH, int minW, int minH)
        {
            if (form == null) return;
            try
            {
                Rectangle wa = Screen.PrimaryScreen.WorkingArea;
                int availW = wa.Width - 24;   // margen para no tocar los bordes
                int availH = wa.Height - 24;
                if (availW < 320) availW = 320;
                if (availH < 240) availH = 240;

                float scale = Math.Min(1.0f, Math.Min((float)availW / designW, (float)availH / designH));

                if (scale < 1.0f)
                {
                    // Guarda los anclajes y los quita temporalmente para no interfirir con el escalado
                    List<Control> ctrls = new List<Control>();
                    List<AnchorStyles> anchors = new List<AnchorStyles>();
                    foreach (Control c in form.Controls)
                    {
                        ctrls.Add(c);
                        anchors.Add(c.Anchor);
                        c.Anchor = AnchorStyles.Top | AnchorStyles.Left;
                    }
                    // Escala posiciones, tamaños y fuentes
                    foreach (Control c in form.Controls)
                    {
                        int x = (int)Math.Round(c.Left * scale);
                        int y = (int)Math.Round(c.Top * scale);
                        int w = (int)Math.Round(c.Width * scale);
                        int h = (int)Math.Round(c.Height * scale);
                        if (w < 4) w = 4;
                        if (h < 4) h = 4;
                        c.SetBounds(x, y, w, h);
                        try
                        {
                            if (c.Font != null)
                            {
                                float fs = c.Font.Size * scale;
                                if (fs < 6f) fs = 6f;
                                c.Font = new Font(c.Font.FontFamily, fs, c.Font.Style);
                            }
                        }
                        catch { }
                    }
                    // Restaura los anclajes originales
                    for (int i = 0; i < ctrls.Count; i++)
                    {
                        try { ctrls[i].Anchor = anchors[i]; } catch { }
                    }
                }

                int finalW = (int)Math.Round(designW * scale);
                int finalH = (int)Math.Round(designH * scale);
                if (finalW > availW) finalW = availW;
                if (finalH > availH) finalH = availH;
                if (finalW < 200) finalW = 200;
                if (finalH < 150) finalH = 150;

                form.MinimumSize = new Size(Math.Min(minW, finalW), Math.Min(minH, finalH));
                form.Width = finalW;
                form.Height = finalH;

                // Centra dentro del área de trabajo (siempre completa y visible)
                form.StartPosition = FormStartPosition.Manual;
                form.Location = new Point(
                    wa.X + Math.Max(0, (wa.Width - form.Width) / 2),
                    wa.Y + Math.Max(0, (wa.Height - form.Height) / 2));
            }
            catch { }
        }
    }

    public static class Util
    {
        // Archivos internos de P2PSync que nunca se sincronizan
        public static bool IsInternal(string rel)
        {
            string name = Path.GetFileName(rel);
            return name.StartsWith(".p2p", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith(".part", StringComparison.OrdinalIgnoreCase)
                || name.Contains(".part-")
                || name.Contains(".server-")
                || name.Contains(".sync-conflict");
        }

        // ----------------------------------------------------------------------
        // .stignore: reglas de lo que NUNCA se sincroniza (node_modules, .venv,
        // __pycache__, *.log...). El archivo vive en la raíz de la carpeta
        // compartida. Antes existía el archivo pero el código NO lo leía: el
        // servidor intentaba hashear los 50.000+ archivos de node_modules y
        // la sincronización raíz tardaba decenas de minutos.
        // Patrones: nombre exacto (node_modules), comodines (*.log, piper-key*)
        // y comentarios (// o #).
        // ----------------------------------------------------------------------
        public static class Ignore
        {
            static List<string> _patterns = new List<string>();
            static string _loadedRoot = "";

            public static void Load(string root)
            {
                try
                {
                    if (_loadedRoot == root) return;   // ya cargado para esta raíz
                    _patterns.Clear();
                    _loadedRoot = root ?? "";
                    // Busca .stignore en la raíz y, si no está, en las carpeta
                    // padre: así al sincronizar un proyecto concreto también se
                    // aplican las reglas de la carpeta compartida.
                    string dir = _loadedRoot;
                    string path = "";
                    while (!string.IsNullOrEmpty(dir))
                    {
                        string cand = Path.Combine(dir, ".stignore");
                        if (File.Exists(cand)) { path = cand; break; }
                        string parent = Path.GetDirectoryName(dir);
                        if (parent == dir) break;
                        dir = parent;
                    }
                    if (path == "") return;
                    foreach (string raw in File.ReadAllLines(path))
                    {
                        string line = raw.Trim();
                        if (line == "" || line.StartsWith("//") || line.StartsWith("#")) continue;
                        _patterns.Add(line);
                    }
                }
                catch { }
            }

            static bool Match(string pattern, string name)
            {
                // glob simple: * => .*   ? => .   (case-insensitive)
                string rx = "^" + System.Text.RegularExpressions.Regex.Escape(pattern)
                    .Replace("\\*", ".*").Replace("\\?", ".") + "$";
                return System.Text.RegularExpressions.Regex.IsMatch(name, rx,
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            }

            public static bool IsIgnoredFile(string name)
            {
                foreach (string p in _patterns)
                    if (Match(p, name)) return true;
                return false;
            }

            public static bool IsIgnoredDir(string name)
            {
                foreach (string p in _patterns)
                {
                    if (p.Contains("*") && !p.Contains("/"))
                    {
                        // los comodines tipo *.log aplican a archivos, no a carpetas
                        if (p.StartsWith("*.")) continue;
                    }
                    if (Match(p, name)) return true;
                }
                return false;
            }

            public static int Count { get { return _patterns.Count; } }
        }

        public static string Sha256File(string path)
        {
            using (SHA256 sha = SHA256.Create())
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                byte[] h = sha.ComputeHash(fs);
                StringBuilder sb = new StringBuilder();
                for (int i = 0; i < h.Length; i++) sb.Append(h[i].ToString("x2"));
                return sb.ToString();
            }
        }

        // Rutas que no se pudieron leer (permisos, archivos bloqueados, etc.)
        public static List<string> Skipped = new List<string>();


        public static List<FileEntry> BuildManifest(string root)
        {
            List<FileEntry> list = new List<FileEntry>();
            Skipped.Clear();
            if (!Directory.Exists(root)) return list;
            Ignore.Load(root);   // lee .stignore de la raíz (node_modules, *.log, ...)
            Walk(root, root, list);
            list.Sort(delegate(FileEntry a, FileEntry b) { return string.CompareOrdinal(a.Rel, b.Rel); });
            return list;
        }

        // ------------------------------------------------------------------
        // Caché de manifiestos con TTL: evita recalcular hashes de toda la
        // carpeta en cada consulta (el watcher consulta cada 10 s).
        // ------------------------------------------------------------------
        class ManifestCacheEnt { public List<FileEntry> Entries; public DateTime When; }
        static Dictionary<string, ManifestCacheEnt> s_manCache = new Dictionary<string, ManifestCacheEnt>(StringComparer.OrdinalIgnoreCase);
        static object s_manCacheLock = new object();

        public static List<FileEntry> BuildManifestCached(string root, int ttlSeg)
        {
            if (string.IsNullOrEmpty(root)) return new List<FileEntry>();
            lock (s_manCacheLock)
            {
                ManifestCacheEnt hit;
                if (s_manCache.TryGetValue(root, out hit) && (DateTime.Now - hit.When).TotalSeconds < ttlSeg)
                    return new List<FileEntry>(hit.Entries);
            }
            List<FileEntry> fresh = BuildManifest(root);
            lock (s_manCacheLock)
                s_manCache[root] = new ManifestCacheEnt { Entries = fresh, When = DateTime.Now };
            return new List<FileEntry>(fresh);
        }

        public static void InvalidarManifestCache(string root)
        {
            if (string.IsNullOrEmpty(root)) return;
            lock (s_manCacheLock) s_manCache.Remove(root);
        }

        // Recorre una carpeta y entrega cada archivo a medida que lo procesa
        // (manifiesto en streaming: no corta la conexion en carpetas enormes)
        public static void WalkStream(string root, Action<FileEntry> onEntry)
        {
            Skipped.Clear();
            if (!Directory.Exists(root)) return;
            Ignore.Load(root);   // lee .stignore de la raíz (node_modules, *.log, ...)
            WalkStreamRec(root, root, onEntry);
        }

        static void WalkStreamRec(string root, string dir, Action<FileEntry> cb)
        {
            string[] files = null;
            try { files = Directory.GetFiles(dir); }
            catch (DirectoryNotFoundException) { /* junction/enlace roto: sin contenido que sincronizar */ }
            catch { Skipped.Add(dir); }
            if (files != null)
            {
                foreach (string f in files)
                {
                    string rel = f.Substring(root.Length).TrimStart('\\', '/');
                    if (IsInternal(rel)) continue;
                    if (Ignore.IsIgnoredFile(Path.GetFileName(f))) continue;   // .stignore
                    try
                    {
                        FileInfo fi = new FileInfo(f);
                        FileEntry e = new FileEntry();
                        e.Rel = rel;
                        e.Size = fi.Length;
                        e.Hash = Sha256File(f);
                        cb(e);
                    }
                    catch (DirectoryNotFoundException) { }
                    catch (FileNotFoundException) { }
                    catch { Skipped.Add(f); }
                }
            }
            string[] dirs = null;
            try { dirs = Directory.GetDirectories(dir); } catch { }
            if (dirs != null) foreach (string d in dirs)
            {
                if (Ignore.IsIgnoredDir(Path.GetFileName(d))) continue;   // .stignore: no entrar (node_modules, .venv, ...)
                WalkStreamRec(root, d, cb);
            }
        }
        static void Walk(string root, string dir, List<FileEntry> list)
        {
            string[] files = null;
            try { files = Directory.GetFiles(dir); }
            catch (DirectoryNotFoundException) { /* junction/enlace roto: sin contenido que sincronizar */ }
            catch { Skipped.Add(dir); }
            if (files != null)
            {
                foreach (string f in files)
                {
                    string rel = f.Substring(root.Length).TrimStart('\\', '/');
                    if (IsInternal(rel)) continue;
                    if (Ignore.IsIgnoredFile(Path.GetFileName(f))) continue;   // .stignore
                    try
                    {
                        FileInfo fi = new FileInfo(f);
                        FileEntry e = new FileEntry();
                        e.Rel = rel;
                        e.Size = fi.Length;
                        e.Hash = Sha256File(f);
                        list.Add(e);
                    }
                    catch (DirectoryNotFoundException) { }
                    catch (FileNotFoundException) { }
                    catch { Skipped.Add(f); }
                }
            }
            string[] dirs = null;
            try { dirs = Directory.GetDirectories(dir); }
            catch { }
            if (dirs != null) foreach (string d in dirs)
            {
                if (Ignore.IsIgnoredDir(Path.GetFileName(d))) continue;   // .stignore: no entrar (node_modules, .venv, ...)
                Walk(root, d, list);
            }
        }

        public static string SafeJoin(string root, string rel)
        {
            if (rel == null) rel = "";
            rel = rel.Replace('/', '\\').TrimStart('\\');
            if (rel.IndexOf("..", StringComparison.Ordinal) >= 0) throw new Exception("Ruta no permitida: " + rel);
            string rootFull = Path.GetFullPath(root);
            string full = Path.GetFullPath(Path.Combine(rootFull, rel));
            if (!full.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase))
                throw new Exception("Ruta fuera del directorio: " + rel);
            return full;
        }

        // Comprueba si se puede escribir en una carpeta (solo lectura, permisos, etc.)
        public static bool CanWrite(string folder)
        {
            try
            {
                string probe = Path.Combine(folder, ".p2pwrite-test");
                File.WriteAllText(probe, "x");
                File.Delete(probe);
                return true;
            }
            catch { return false; }
        }

        public static string Human(long bytes)
        {
            if (bytes >= 1024L * 1024L * 1024L) return (bytes / 1073741824.0).ToString("0.00") + " GB";
            if (bytes >= 1024L * 1024L) return (bytes / 1048576.0).ToString("0.00") + " MB";
            if (bytes >= 1024L) return (bytes / 1024.0).ToString("0.0") + " KB";
            return bytes + " B";
        }
    }

    // --------------------------------------------------------------------------
    // Estado local: último hash sincronizado de cada archivo (.p2pstate)
    // Permite saber qué cambió en local mientras no había servidor.
    // --------------------------------------------------------------------------
    public class SyncState
    {
        public Dictionary<string, string> Hashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public static SyncState Load(string folder)
        {
            SyncState s = new SyncState();
            string path = Path.Combine(folder, ".p2pstate");
            if (!File.Exists(path)) return s;
            foreach (string line in File.ReadAllLines(path, Encoding.UTF8))
            {
                int i = line.LastIndexOf('|');
                if (i <= 0) continue;
                s.Hashes[line.Substring(0, i)] = line.Substring(i + 1);
            }
            return s;
        }

        public void Save(string folder)
        {
            StringBuilder sb = new StringBuilder();
            List<string> keys = new List<string>(Hashes.Keys);
            keys.Sort(StringComparer.OrdinalIgnoreCase);
            foreach (string k in keys) sb.AppendLine(k + "|" + Hashes[k]);
            File.WriteAllText(Path.Combine(folder, ".p2pstate"), sb.ToString(), new UTF8Encoding(false));
        }
    }

    // --------------------------------------------------------------------------
    // Conexión TCP: líneas de texto UTF-8 + transferencia binaria exacta
    // --------------------------------------------------------------------------
    public class Conn : IDisposable
    {
        public TcpClient Tcp;
        public NetworkStream Stream;
        private byte[] one = new byte[1];

        public Conn(TcpClient tcp)
        {
            Tcp = tcp;
            Tcp.NoDelay = true;
            Stream = tcp.GetStream();
            Stream.ReadTimeout = 120000;  // 2 min: si el otro lado no responde, da error en vez de colgarse para siempre
            Stream.WriteTimeout = 120000;
        }

        public bool TryConnect(string ip, int port, int timeoutMs)
        {
            return false; // no usado: la conexión se hace antes de crear Conn
        }

        public void WriteLine(string s)
        {
            byte[] b = Encoding.UTF8.GetBytes(s + "\n");
            Stream.Write(b, 0, b.Length);
            Stream.Flush();
        }

        public string ReadLine()
        {
            MemoryStream ms = new MemoryStream();
            while (true)
            {
                int n = Stream.Read(one, 0, 1);
                if (n <= 0) throw new IOException("Conexión cerrada");
                if (one[0] == (byte)'\n') break;
                ms.WriteByte(one[0]);
            }
            return Encoding.UTF8.GetString(ms.ToArray()).TrimEnd('\r');
        }

        public void WriteBytes(byte[] buf, int count) { Stream.Write(buf, 0, count); }
        public void Flush() { Stream.Flush(); }

        public void ReadExact(byte[] buf, int count)
        {
            int off = 0;
            while (off < count)
            {
                int n = Stream.Read(buf, off, count - off);
                if (n <= 0) throw new IOException("Conexión cerrada durante la transferencia");
                off += n;
            }
        }

        public void Dispose()
        {
            try { Stream.Close(); } catch { }
            try { Tcp.Close(); } catch { }
        }
    }

    // --------------------------------------------------------------------------
    // Fusión de archivos de texto cuando dos PCs editaron el mismo archivo.
    // LCS (subsecuencia común más larga): las partes iguales quedan una vez y
    // las distintas se unen; si ambos cambiaron la MISMA zona, se marcan
    // con <<<<<<< local / ======= / >>>>>>> servidor (no se pierde nada).
    // --------------------------------------------------------------------------
    public static class Merge
    {
        // Lee un archivo como texto UTF-8 estricto (falla si no es texto válido)
        public static bool TryReadText(string path, out string text, out bool bom)
        {
            text = null; bom = false;
            try
            {
                byte[] bytes = File.ReadAllBytes(path);
                bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
                UTF8Encoding enc = new UTF8Encoding(false, true);
                text = enc.GetString(bytes, bom ? 3 : 0, bytes.Length - (bom ? 3 : 0));
                return true;
            }
            catch { return false; }
        }

        public static void WriteText(string path, string text, bool bom)
        {
            File.WriteAllText(path, text, new UTF8Encoding(bom));
        }

        public static bool IsText(string path)
        {
            try
            {
                byte[] buf = new byte[8000];
                using (FileStream fs = File.OpenRead(path))
                {
                    int n = fs.Read(buf, 0, buf.Length);
                    for (int i = 0; i < n; i++) if (buf[i] == 0) return false;
                }
                return true;
            }
            catch { return false; }
        }

        // Fusiona dos textos de líneas. Devuelve el resultado y si hubo conflictos.
        public static string MergeText(string localText, string serverText, out bool hadConflicts)
        {
            hadConflicts = false;
            string eol = localText.Contains("\r\n") ? "\r\n" : "\n";
            string[] a = localText.Replace("\r\n", "\n").Split('\n');
            string[] b = serverText.Replace("\r\n", "\n").Split('\n');

            // Quitar prefijo y sufijo comunes
            int pre = 0;
            while (pre < a.Length && pre < b.Length && a[pre] == b[pre]) pre++;
            int suf = 0;
            while (suf < a.Length - pre && suf < b.Length - pre && a[a.Length - 1 - suf] == b[b.Length - 1 - suf]) suf++;

            int na = a.Length - pre - suf;
            int nb = b.Length - pre - suf;

            List<string> mid = new List<string>();

            if (na == 0) { for (int i = 0; i < nb; i++) mid.Add(b[pre + i]); }
            else if (nb == 0) { for (int i = 0; i < na; i++) mid.Add(a[pre + i]); }
            else if ((long)na * nb > 4000000L)
            {
                // Demasiado grande para comparar: marcar todo como conflicto
                hadConflicts = true;
                mid.Add("<<<<<<< LOCAL");
                for (int i = 0; i < na; i++) mid.Add(a[pre + i]);
                mid.Add("=======");
                for (int i = 0; i < nb; i++) mid.Add(b[pre + i]);
                mid.Add(">>>>>>> SERVIDOR");
            }
            else
            {
                // LCS
                int[,] dp = new int[na + 1, nb + 1];
                for (int i = na - 1; i >= 0; i--)
                    for (int j = nb - 1; j >= 0; j--)
                        dp[i, j] = a[pre + i] == b[pre + j] ? dp[i + 1, j + 1] + 1 : Math.Max(dp[i + 1, j], dp[i, j + 1]);

                int x = 0, y = 0;
                while (x < na || y < nb)
                {
                    if (x < na && y < nb && a[pre + x] == b[pre + y])
                    {
                        mid.Add(a[pre + x]); x++; y++;
                    }
                    else
                    {
                        // Bloque distinto entre dos anclas comunes
                        int ax = x, by = y;
                        while (ax < na && by < nb && a[pre + ax] != b[pre + by])
                        {
                            // avanzar el lado que más reduzca hasta encontrar un ancla
                            if (dp[ax + 1, by] >= dp[ax, by + 1]) ax++;
                            else by++;
                        }
                        if (ax < na && by < nb && a[pre + ax] == b[pre + by]) { /* ancla encontrada */ }
                        else { if (ax < na) ax = na; else by = nb; }

                        int la = ax - x, lb = by - y;
                        if (la > 0 && lb > 0)
                        {
                            bool iguales = true;
                            if (la == lb) for (int k = 0; k < la; k++) if (a[pre + x + k] != b[pre + y + k]) { iguales = false; break; }
                            else iguales = false;
                            if (iguales) { for (int k = 0; k < la; k++) mid.Add(a[pre + x + k]); }
                            else
                            {
                                // ¿Cada línea solo se extendió (una es prefijo de la otra)?
                                // Ej: "texto" -> "texto más algo": se toma la más larga sin conflicto.
                                bool sePuedeUnir = la == lb;
                                if (sePuedeUnir)
                                {
                                    for (int k = 0; k < la; k++)
                                    {
                                        string x1 = a[pre + x + k], y1 = b[pre + y + k];
                                        if (x1 == y1) continue;
                                        if (x1.StartsWith(y1, StringComparison.Ordinal) || y1.StartsWith(x1, StringComparison.Ordinal)) continue;
                                        sePuedeUnir = false;
                                        break;
                                    }
                                }
                                if (sePuedeUnir)
                                {
                                    for (int k = 0; k < la; k++)
                                    {
                                        string x1 = a[pre + x + k], y1 = b[pre + y + k];
                                        mid.Add(x1.Length >= y1.Length ? x1 : y1);
                                    }
                                }
                                else
                                {
                                    hadConflicts = true;
                                    mid.Add("<<<<<<< LOCAL");
                                    for (int k = 0; k < la; k++) mid.Add(a[pre + x + k]);
                                    mid.Add("=======");
                                    for (int k = 0; k < lb; k++) mid.Add(b[pre + y + k]);
                                    mid.Add(">>>>>>> SERVIDOR");
                                }
                            }
                        }
                        else if (la > 0) { for (int k = 0; k < la; k++) mid.Add(a[pre + x + k]); }
                        else if (lb > 0) { for (int k = 0; k < lb; k++) mid.Add(b[pre + y + k]); }
                        x = ax; y = by;
                    }
                }
            }

            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < pre; i++) sb.Append(a[i]).Append(eol);
            foreach (string l in mid) sb.Append(l).Append(eol);
            for (int i = a.Length - suf; i < a.Length; i++) sb.Append(a[i]).Append(i < a.Length - 1 ? eol : "");
            return sb.ToString();
        }
    }

    // --------------------------------------------------------------------------
    // Escribe en dos destinos a la vez (ventana + archivo de log)
    // --------------------------------------------------------------------------
    public class TeeWriter : TextWriter
    {
        private TextWriter a, b;
        public TeeWriter(TextWriter a, TextWriter b) { this.a = a; this.b = b; }
        public override Encoding Encoding { get { return Encoding.UTF8; } }
        public override void Write(char c) { Write(c.ToString()); }
        public override void Write(string s)
        {
            // ARCHIVO PRIMERO: si la UI se cuelga (Invoke bloqueante), el log
            // de archivo sigue creciendo y se puede diagnosticar el problema.
            try { b.Write(s); } catch { }
            try { a.Write(s); } catch { }
        }
        public override void WriteLine(string s) { Write(s + "\r\n"); }
    }

    // --------------------------------------------------------------------------
    // Log de diagnóstico directo a archivo (cli-dbg.log): NO pasa por la UI ni
    // por Console, así que sirve para saber dónde se cuelga el programa aunque
    // la interfaz esté bloqueada.
    // --------------------------------------------------------------------------
    public static class Dbg
    {
        static readonly string Path_ = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "cli-dbg.log");
        public static void W(string msg)
        {
            try
            {
                File.AppendAllText(Path_, "[" + DateTime.Now.ToString("HH:mm:ss.fff") + "] " + msg + "\r\n");
            }
            catch { }
        }
    }

    // --------------------------------------------------------------------------
    // Redirige la salida de consola a un cuadro de texto de la ventana
    // --------------------------------------------------------------------------
    // Log con COLORES en la ventana: errores en rojo, exitos en verde,
    // avisos en amarillo. Siempre se desplaza a la ultima linea.
    public class RichLogWriter : TextWriter
    {
        private RichTextBox box;
        private StringBuilder pend = new StringBuilder();

        public RichLogWriter(RichTextBox b) { box = b; }
        public override Encoding Encoding { get { return Encoding.UTF8; } }
        public override void Write(char c) { Write(c.ToString()); }

        public override void Write(string s)
        {
            if (s == null) return;
            pend.Append(s);
            while (true)
            {
                string full = pend.ToString();
                int idx = full.IndexOf('\n');
                if (idx < 0) break;
                string line = full.Substring(0, idx).TrimEnd('\r');
                pend.Remove(0, idx + 1);
                Color color = Color.FromArgb(200, 210, 220);
                string low = line.ToLowerInvariant();
                if (low.Contains("error") || low.Contains("fall") || low.Contains("rechaz") || low.Contains("denegad"))
                    color = Color.FromArgb(255, 110, 110);
                else if (low.Contains("[ok]") || low.Contains("exitosa") || low.Contains("completado") || low.Contains("sincronizado") || low.Contains("montado"))
                    color = Color.FromArgb(120, 220, 140);
                else if (low.Contains("aviso") || low.Contains("advertencia") || low.Contains("pendiente"))
                    color = Color.FromArgb(255, 200, 90);
                AppendLine(line, color);
            }
        }

        private void AppendLine(string line, Color color)
        {
            try
            {
                if (box == null || box.IsDisposed || !box.IsHandleCreated) return;
                box.Invoke((MethodInvoker)delegate
                {
                    box.SelectionStart = box.TextLength;
                    box.SelectionLength = 0;
                    box.SelectionColor = color;
                    box.AppendText(line + "\r\n");
                    box.SelectionStart = box.TextLength;
                    box.ScrollToCaret();
                });
            }
            catch { }
        }
    }
    public class TextBoxWriter : TextWriter
    {
        private TextBox box;
        public TextBoxWriter(TextBox b) { box = b; }
        public override Encoding Encoding { get { return Encoding.UTF8; } }
        public override void Write(char c) { Write(c.ToString()); }
        public override void Write(string s)
        {
            if (s == null) return;
            try
            {
                if (box == null || box.IsDisposed || !box.IsHandleCreated) return;
                box.Invoke((MethodInvoker)delegate
                {
                    box.AppendText(s);
                    box.SelectionStart = box.TextLength;
                    box.ScrollToCaret();
                });
            }
            catch { }
        }
        public override void WriteLine(string s) { Write(s + "\r\n"); }
    }

    // --------------------------------------------------------------------------
    // Utilidades del sistema (Windows)
    // --------------------------------------------------------------------------
    public static class Sys
    {
        public static bool IsAdmin()
        {
            try
            {
                WindowsIdentity id = WindowsIdentity.GetCurrent();
                WindowsPrincipal p = new WindowsPrincipal(id);
                return p.IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch { return false; }
        }

        public static void SelfElevate()
        {
            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = System.Reflection.Assembly.GetExecutingAssembly().Location;
            psi.UseShellExecute = true;
            psi.Verb = "runas";
            Process.Start(psi);
        }

        public static int Run(string exe, string args, out string output)
        {
            ProcessStartInfo psi = new ProcessStartInfo(exe, args);
            psi.UseShellExecute = false;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.CreateNoWindow = true;
            Process p = Process.Start(psi);
            output = p.StandardOutput.ReadToEnd();
            string err = p.StandardError.ReadToEnd();
            p.WaitForExit();
            if (!string.IsNullOrEmpty(err.Trim())) output = output + "\n" + err;
            return p.ExitCode;
        }

        // Crea el acceso directo en el escritorio si no existe (con ícono)
                public static void EnsureShortcut(string exePath, string name, string desc)
        {
            // Desactivado. Si se desea, crear el acceso directo manualmente.
        }


        public static Icon MakeTrayIcon()
        {
            try
            {
                Bitmap bmp = new Bitmap(32, 32);
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.Transparent);
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(60, 160, 90)))
                        g.FillEllipse(b, 2, 2, 28, 28);
                    using (Pen p = new Pen(Color.White, 2))
                    {
                        g.DrawLine(p, 10, 16, 15, 22);
                        g.DrawLine(p, 15, 22, 22, 10);
                    }
                }
                return Icon.FromHandle(bmp.GetHicon());
            }
            catch { return SystemIcons.Application; }
        }
public static string LocalIp()
        {
            try
            {
                using (Socket s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
                {
                    s.Connect("8.8.8.8", 65530);
                    System.Net.IPEndPoint ep = (System.Net.IPEndPoint)s.LocalEndPoint;
                    return ep.Address.ToString();
                }
            }
            catch { return "127.0.0.1"; }
        }
    }
}
