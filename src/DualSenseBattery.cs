// Lugom Dualsense Systray - ícone na bandeja do Windows com nível de bateria e alertas.
// Compilar (sem dependências): build.cmd
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

[assembly: System.Reflection.AssemblyTitle("Lugom Dualsense Systray")]
[assembly: System.Reflection.AssemblyProduct("Lugom Dualsense Systray")]
[assembly: System.Reflection.AssemblyVersion("1.0.0.0")]

namespace DualSenseBattery
{
    enum ChargeState { Discharging, Charging, Full, Error }

    class ControllerStatus
    {
        public string Path;
        public string Id;         // MAC do controle (igual no USB e no Bluetooth)
        public bool Bluetooth;
        public bool Edge;
        public int Percent;       // 0..100, em passos de 10
        public ChargeState State;

        public string Name { get { return Edge ? "DualSense Edge" : "DualSense"; } }

        public string StateText
        {
            get
            {
                switch (State)
                {
                    case ChargeState.Charging: return "carregando";
                    case ChargeState.Full: return "carregado";
                    case ChargeState.Error: return "erro de carga";
                    default: return Bluetooth ? "Bluetooth" : "USB";
                }
            }
        }
    }

    // ---------------------------------------------------------------- HID
    static class Hid
    {
        const ushort SonyVid = 0x054C;
        const ushort DualSensePid = 0x0CE6;
        const ushort DualSenseEdgePid = 0x0DF2;

        [StructLayout(LayoutKind.Sequential)]
        struct SP_DEVICE_INTERFACE_DATA { public int cbSize; public Guid InterfaceClassGuid; public int Flags; public IntPtr Reserved; }

        [StructLayout(LayoutKind.Sequential)]
        struct HIDD_ATTRIBUTES { public int Size; public ushort VendorID; public ushort ProductID; public ushort VersionNumber; }

        [StructLayout(LayoutKind.Sequential)]
        struct HIDP_CAPS
        {
            public ushort Usage, UsagePage, InputReportByteLength, OutputReportByteLength, FeatureReportByteLength;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)] public ushort[] Reserved;
            public ushort NumberLinkCollectionNodes, NumberInputButtonCaps, NumberInputValueCaps, NumberInputDataIndices,
                NumberOutputButtonCaps, NumberOutputValueCaps, NumberOutputDataIndices,
                NumberFeatureButtonCaps, NumberFeatureValueCaps, NumberFeatureDataIndices;
        }

        [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid guid);
        [DllImport("hid.dll")] static extern bool HidD_GetAttributes(SafeFileHandle h, ref HIDD_ATTRIBUTES a);
        [DllImport("hid.dll")] static extern bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr data);
        [DllImport("hid.dll")] static extern bool HidD_FreePreparsedData(IntPtr data);
        [DllImport("hid.dll")] static extern int HidP_GetCaps(IntPtr data, ref HIDP_CAPS caps);
        [DllImport("hid.dll")] static extern bool HidD_GetFeature(SafeFileHandle h, byte[] buf, int len);

        [DllImport("setupapi.dll", CharSet = CharSet.Auto)]
        static extern IntPtr SetupDiGetClassDevs(ref Guid g, IntPtr enumerator, IntPtr parent, int flags);
        [DllImport("setupapi.dll")]
        static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr devInfo, ref Guid g, int index, ref SP_DEVICE_INTERFACE_DATA d);
        [DllImport("setupapi.dll", CharSet = CharSet.Auto)]
        static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set, ref SP_DEVICE_INTERFACE_DATA d, IntPtr detail, int size, out int required, IntPtr devInfo);
        [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Auto)]
        static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr sec, uint disp, uint flags, IntPtr tmpl);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool ReadFile(SafeFileHandle h, byte[] buf, int len, IntPtr read, ref NativeOverlapped ov);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GetOverlappedResult(SafeFileHandle h, ref NativeOverlapped ov, out int read, bool wait);
        [DllImport("kernel32.dll")] static extern bool CancelIoEx(SafeFileHandle h, ref NativeOverlapped ov);

        const uint GENERIC_READ = 0x80000000, GENERIC_WRITE = 0x40000000;
        const uint FILE_SHARE_READ = 1, FILE_SHARE_WRITE = 2, OPEN_EXISTING = 3, FILE_FLAG_OVERLAPPED = 0x40000000;
        const int DIGCF_PRESENT = 2, DIGCF_DEVICEINTERFACE = 0x10, ERROR_IO_PENDING = 997;

        static List<string> EnumerateHidPaths()
        {
            var paths = new List<string>();
            Guid g; HidD_GetHidGuid(out g);
            IntPtr set = SetupDiGetClassDevs(ref g, IntPtr.Zero, IntPtr.Zero, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
            if (set == new IntPtr(-1)) return paths;
            try
            {
                var d = new SP_DEVICE_INTERFACE_DATA();
                d.cbSize = Marshal.SizeOf(d);
                for (int i = 0; SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref g, i, ref d); i++)
                {
                    int req;
                    SetupDiGetDeviceInterfaceDetail(set, ref d, IntPtr.Zero, 0, out req, IntPtr.Zero);
                    if (req <= 0) continue;
                    IntPtr buf = Marshal.AllocHGlobal(req);
                    try
                    {
                        Marshal.WriteInt32(buf, IntPtr.Size == 8 ? 8 : 4 + Marshal.SystemDefaultCharSize);
                        if (SetupDiGetDeviceInterfaceDetail(set, ref d, buf, req, out req, IntPtr.Zero))
                            paths.Add(Marshal.PtrToStringAuto(new IntPtr(buf.ToInt64() + 4)));
                    }
                    finally { Marshal.FreeHGlobal(buf); }
                }
            }
            finally { SetupDiDestroyDeviceInfoList(set); }
            return paths;
        }

        public static List<ControllerStatus> ReadAll()
        {
            var result = new List<ControllerStatus>();
            foreach (string path in EnumerateHidPaths())
            {
                string p = path.ToLowerInvariant();
                // Filtro rápido pelo caminho (USB: vid_054c, Bluetooth: ..._vid&0002054c)
                if (!p.Contains("054c")) continue;
                try
                {
                    ControllerStatus s = ReadOne(path);
                    if (s == null) continue;
                    // Com cabo e Bluetooth ao mesmo tempo, o mesmo controle aparece duas vezes:
                    // fica uma entrada só, preferindo a USB.
                    int dup = result.FindIndex(x => x.Id == s.Id);
                    if (dup < 0) result.Add(s);
                    else if (result[dup].Bluetooth && !s.Bluetooth) result[dup] = s;
                }
                catch { /* dispositivo sumiu ou está em uso exclusivo */ }
            }
            return result;
        }

        static ControllerStatus ReadOne(string path)
        {
            using (SafeFileHandle h = CreateFile(path, GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE,
                       IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_OVERLAPPED, IntPtr.Zero))
            {
                if (h.IsInvalid) return null;

                var attr = new HIDD_ATTRIBUTES();
                attr.Size = Marshal.SizeOf(attr);
                if (!HidD_GetAttributes(h, ref attr) || attr.VendorID != SonyVid) return null;
                if (attr.ProductID != DualSensePid && attr.ProductID != DualSenseEdgePid) return null;

                IntPtr pre;
                if (!HidD_GetPreparsedData(h, out pre)) return null;
                var caps = new HIDP_CAPS();
                try { HidP_GetCaps(pre, ref caps); } finally { HidD_FreePreparsedData(pre); }

                // USB: relatório de entrada 0x01 com 64 bytes. Bluetooth: 0x31 com 78 bytes.
                bool bt = caps.InputReportByteLength > 64;

                if (bt)
                {
                    // Ler o feature report 0x05 (calibração) faz o controle passar a enviar
                    // o relatório completo 0x31, que contém a bateria.
                    var feat = new byte[Math.Max((int)caps.FeatureReportByteLength, 41)];
                    feat[0] = 0x05;
                    HidD_GetFeature(h, feat, feat.Length);
                }

                // Feature report 0x09 (pareamento) traz o MAC do controle nos bytes 1..6,
                // tanto no USB quanto no Bluetooth.
                string id = path.ToLowerInvariant();
                var pairing = new byte[Math.Max((int)caps.FeatureReportByteLength, 20)];
                pairing[0] = 0x09;
                if (HidD_GetFeature(h, pairing, pairing.Length))
                    id = string.Format("{0:X2}:{1:X2}:{2:X2}:{3:X2}:{4:X2}:{5:X2}",
                        pairing[6], pairing[5], pairing[4], pairing[3], pairing[2], pairing[1]);

                byte wantedId = bt ? (byte)0x31 : (byte)0x01;
                int statusOffset = bt ? 54 : 53;
                var buf = new byte[caps.InputReportByteLength];

                for (int tries = 0; tries < 30; tries++)
                {
                    int n = ReadReport(h, buf, 1500);
                    if (n <= 0) return null;
                    if (buf[0] != wantedId || n <= statusOffset) continue;

                    byte status = buf[statusOffset];
                    int level = status & 0x0F;          // 0..10
                    int charge = (status & 0xF0) >> 4;  // 0 descarregando, 1 carregando, 2 cheio

                    var s = new ControllerStatus();
                    s.Path = path;
                    s.Id = id;
                    s.Bluetooth = bt;
                    s.Edge = attr.ProductID == DualSenseEdgePid;
                    s.Percent = Math.Min(level * 10, 100);
                    switch (charge)
                    {
                        case 0: s.State = ChargeState.Discharging; break;
                        case 1: s.State = ChargeState.Charging; break;
                        case 2: s.State = ChargeState.Full; s.Percent = 100; break;
                        default: s.State = ChargeState.Error; break;
                    }
                    return s;
                }
                return null;
            }
        }

        static int ReadReport(SafeFileHandle h, byte[] buf, int timeoutMs)
        {
            using (var ev = new ManualResetEvent(false))
            {
                var ov = new NativeOverlapped();
                ov.EventHandle = ev.SafeWaitHandle.DangerousGetHandle();
                var pin = GCHandle.Alloc(buf, GCHandleType.Pinned);
                try
                {
                    if (!ReadFile(h, buf, buf.Length, IntPtr.Zero, ref ov) && Marshal.GetLastWin32Error() != ERROR_IO_PENDING)
                        return -1;
                    if (!ev.WaitOne(timeoutMs))
                    {
                        CancelIoEx(h, ref ov);
                        int dummy; GetOverlappedResult(h, ref ov, out dummy, true);
                        return -1;
                    }
                    int read;
                    return GetOverlappedResult(h, ref ov, out read, false) ? read : -1;
                }
                finally { pin.Free(); }
            }
        }
    }

    // ---------------------------------------------------------------- Configurações
    class Settings
    {
        public static readonly int[] ChargeOptions = { 50, 60, 70, 80, 90, 100 };
        public static readonly int[] LowOptions = { 50, 40, 30, 20, 10 };

        public HashSet<int> ChargeAlerts = new HashSet<int> { 100 };
        public HashSet<int> LowAlerts = new HashSet<int> { 20 };
        public bool ShowNumber = true;
        public int IntervalSeconds = 30;

        static string FilePath
        {
            get
            {
                string dir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DualSenseBattery");
                Directory.CreateDirectory(dir);
                return System.IO.Path.Combine(dir, "settings.ini");
            }
        }

        public static Settings Load()
        {
            var s = new Settings();
            try
            {
                if (!File.Exists(FilePath)) return s;
                foreach (string line in File.ReadAllLines(FilePath))
                {
                    int eq = line.IndexOf('=');
                    if (eq < 0) continue;
                    string k = line.Substring(0, eq).Trim(), v = line.Substring(eq + 1).Trim();
                    if (k == "charge") s.ChargeAlerts = ParseSet(v);
                    else if (k == "low") s.LowAlerts = ParseSet(v);
                    else if (k == "number") s.ShowNumber = v == "1";
                    else if (k == "interval") { int i; if (int.TryParse(v, out i) && i >= 5) s.IntervalSeconds = i; }
                }
            }
            catch { }
            return s;
        }

        public void Save()
        {
            try
            {
                File.WriteAllLines(FilePath, new[] {
                    "charge=" + string.Join(",", ChargeAlerts),
                    "low=" + string.Join(",", LowAlerts),
                    "number=" + (ShowNumber ? "1" : "0"),
                    "interval=" + IntervalSeconds
                });
            }
            catch { }
        }

        static HashSet<int> ParseSet(string v)
        {
            var set = new HashSet<int>();
            foreach (string part in v.Split(','))
            {
                int i;
                if (int.TryParse(part.Trim(), out i)) set.Add(i);
            }
            return set;
        }
    }

    // ---------------------------------------------------------------- App da bandeja
    class TrayApp : ApplicationContext
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string RunName = "DualSenseBattery";

        readonly NotifyIcon tray = new NotifyIcon();
        readonly ContextMenuStrip menu = new ContextMenuStrip();
        readonly ToolStripMenuItem statusItem = new ToolStripMenuItem("Procurando controle...");
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        readonly Control invoker = new Control();
        readonly Settings settings = Settings.Load();

        // Alertas já disparados por controle (chave = MAC do controle)
        readonly Dictionary<string, HashSet<string>> fired = new Dictionary<string, HashSet<string>>();
        readonly Dictionary<string, ControllerStatus> last = new Dictionary<string, ControllerStatus>();
        List<ControllerStatus> current = new List<ControllerStatus>();
        IntPtr iconHandle = IntPtr.Zero;
        int polling;

        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);

        public TrayApp()
        {
            invoker.CreateControl();
            BuildMenu();
            tray.ContextMenuStrip = menu;
            tray.MouseClick += delegate(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left) ShowStatusBalloon(); };
            SetIcon(null);
            tray.Visible = true;

            timer.Interval = settings.IntervalSeconds * 1000;
            timer.Tick += delegate { Poll(); };
            timer.Start();
            Poll();
        }

        void BuildMenu()
        {
            statusItem.Enabled = false;
            menu.Items.Add(statusItem);
            menu.Items.Add(new ToolStripSeparator());

            var chargeMenu = new ToolStripMenuItem("Avisar ao carregar até");
            foreach (int pct in Settings.ChargeOptions)
                chargeMenu.DropDownItems.Add(MakeToggle(pct == 100 ? "100% (carga completa)" : pct + "%", settings.ChargeAlerts, pct));
            menu.Items.Add(chargeMenu);

            var lowMenu = new ToolStripMenuItem("Avisar quando cair para");
            foreach (int pct in Settings.LowOptions)
                lowMenu.DropDownItems.Add(MakeToggle(pct + "%", settings.LowAlerts, pct));
            menu.Items.Add(lowMenu);

            var intervalMenu = new ToolStripMenuItem("Verificar a cada");
            foreach (int sec in new[] { 15, 30, 60, 120, 300 })
            {
                int captured = sec;
                var item = new ToolStripMenuItem(sec < 60 ? sec + " segundos" : (sec / 60) + (sec == 60 ? " minuto" : " minutos"));
                item.Checked = settings.IntervalSeconds == sec;
                item.Click += delegate
                {
                    settings.IntervalSeconds = captured;
                    settings.Save();
                    timer.Interval = captured * 1000;
                    foreach (ToolStripMenuItem other in intervalMenu.DropDownItems) other.Checked = other == item;
                };
                intervalMenu.DropDownItems.Add(item);
            }
            menu.Items.Add(intervalMenu);

            var numberItem = new ToolStripMenuItem("Mostrar número no ícone");
            numberItem.Checked = settings.ShowNumber;
            numberItem.Click += delegate
            {
                settings.ShowNumber = !settings.ShowNumber;
                numberItem.Checked = settings.ShowNumber;
                settings.Save();
                RefreshUi();
            };
            menu.Items.Add(numberItem);

            var startupItem = new ToolStripMenuItem("Iniciar com o Windows");
            startupItem.Checked = IsStartupEnabled();
            startupItem.Click += delegate
            {
                SetStartup(!IsStartupEnabled());
                startupItem.Checked = IsStartupEnabled();
            };
            menu.Items.Add(startupItem);

            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Atualizar agora", null, delegate { Poll(); });
            menu.Items.Add("Testar notificação", null, delegate
            {
                tray.ShowBalloonTip(5000, "DualSense", "Assim chegam os alertas de bateria.", ToolTipIcon.Info);
            });
            menu.Items.Add("Sair", null, delegate { ExitThread(); });
        }

        ToolStripMenuItem MakeToggle(string text, HashSet<int> set, int value)
        {
            var item = new ToolStripMenuItem(text);
            item.Checked = set.Contains(value);
            item.CheckOnClick = true;
            item.CheckedChanged += delegate
            {
                if (item.Checked) set.Add(value); else set.Remove(value);
                settings.Save();
            };
            return item;
        }

        void Poll()
        {
            if (Interlocked.Exchange(ref polling, 1) == 1) return;
            ThreadPool.QueueUserWorkItem(delegate
            {
                List<ControllerStatus> list;
                try { list = Hid.ReadAll(); } catch { list = new List<ControllerStatus>(); }
                try { invoker.BeginInvoke(new Action(delegate { OnPolled(list); })); }
                catch { }
                Interlocked.Exchange(ref polling, 0);
            });
        }

        void OnPolled(List<ControllerStatus> list)
        {
            current = list;
            foreach (ControllerStatus s in list) CheckAlerts(s);

            var gone = new List<string>();
            foreach (string k in last.Keys) if (!list.Exists(x => x.Id == k)) gone.Add(k);
            foreach (string k in gone) { last.Remove(k); fired.Remove(k); }
            foreach (ControllerStatus s in list) last[s.Id] = s;

            RefreshUi();
        }

        void CheckAlerts(ControllerStatus s)
        {
            HashSet<string> f;
            if (!fired.TryGetValue(s.Id, out f))
            {
                f = new HashSet<string>();
                fired[s.Id] = f;
                // Ao conectar, marca como já disparados os limites já ultrapassados,
                // para não chover notificações de cara.
                foreach (int pct in Settings.ChargeOptions) if (s.Percent >= pct) f.Add("c" + pct);
                foreach (int pct in Settings.LowOptions) if (s.Percent <= pct) f.Add("l" + pct);
                return;
            }

            bool charging = s.State == ChargeState.Charging || s.State == ChargeState.Full;

            foreach (int pct in Settings.ChargeOptions)
            {
                string key = "c" + pct;
                bool reached = pct == 100 ? s.State == ChargeState.Full || s.Percent >= 100 : s.Percent >= pct;
                if (charging && reached)
                {
                    if (!f.Contains(key) && settings.ChargeAlerts.Contains(pct))
                        Notify(s.Name + (pct == 100 ? " carregado!" : " chegou a " + pct + "%"),
                            pct == 100 ? "Bateria em 100%. Já pode desconectar o cabo." : "Bateria em " + s.Percent + "% e carregando.",
                            ToolTipIcon.Info);
                    f.Add(key);
                }
                else if (s.Percent < pct) f.Remove(key);
            }

            foreach (int pct in Settings.LowOptions)
            {
                string key = "l" + pct;
                if (!charging && s.Percent <= pct)
                {
                    if (!f.Contains(key) && settings.LowAlerts.Contains(pct))
                        Notify(s.Name + " com " + s.Percent + "% de bateria",
                            pct <= 20 ? "Bateria baixa — hora de carregar." : "A bateria caiu para " + s.Percent + "%.",
                            pct <= 20 ? ToolTipIcon.Warning : ToolTipIcon.Info);
                    f.Add(key);
                }
                else if (charging || s.Percent > pct) f.Remove(key);
            }
        }

        void Notify(string title, string text, ToolTipIcon icon)
        {
            tray.ShowBalloonTip(8000, title, text, icon);
        }

        void ShowStatusBalloon()
        {
            if (current.Count == 0)
                tray.ShowBalloonTip(3000, "DualSense", "Nenhum controle encontrado.", ToolTipIcon.None);
            else
                tray.ShowBalloonTip(3000, "DualSense", Describe("\n"), ToolTipIcon.None);
        }

        string Describe(string sep)
        {
            var parts = new List<string>();
            foreach (ControllerStatus s in current)
                parts.Add(s.Name + ": " + s.Percent + "% (" + s.StateText + ")");
            return string.Join(sep, parts);
        }

        void RefreshUi()
        {
            ControllerStatus main = null;
            foreach (ControllerStatus s in current)
                if (main == null || s.Percent < main.Percent) main = s;

            string text = current.Count == 0 ? "DualSense: não conectado" : Describe("\n");
            statusItem.Text = current.Count == 0 ? "Nenhum controle conectado" : Describe("  |  ");
            tray.Text = text.Length > 63 ? text.Substring(0, 63) : text;
            SetIcon(main);
        }

        // ------------------------------------------------------------ Ícone
        void SetIcon(ControllerStatus s)
        {
            int size = Math.Max(SystemInformation.SmallIconSize.Width, 16) * 2; // desenha em alta e o Windows reduz
            using (var bmp = new Bitmap(size, size))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.Clear(Color.Transparent);

                if (s == null) DrawDisconnected(g, size);
                else if (settings.ShowNumber) DrawNumber(g, size, s);
                else DrawBattery(g, size, s);

                IntPtr h = bmp.GetHicon();
                Icon old = tray.Icon;
                tray.Icon = Icon.FromHandle(h);
                if (iconHandle != IntPtr.Zero) DestroyIcon(iconHandle);
                if (old != null) old.Dispose();
                iconHandle = h;
            }
        }

        static Color LevelColor(ControllerStatus s)
        {
            if (s.State == ChargeState.Error) return Color.FromArgb(200, 60, 200);
            if (s.State == ChargeState.Charging || s.State == ChargeState.Full) return Color.FromArgb(40, 150, 255);
            if (s.Percent <= 20) return Color.FromArgb(235, 60, 50);
            if (s.Percent <= 40) return Color.FromArgb(245, 180, 0);
            return Color.FromArgb(60, 190, 90);
        }

        static void DrawBattery(Graphics g, int size, ControllerStatus s)
        {
            float u = size / 32f;
            var body = new RectangleF(1 * u, 8 * u, 26 * u, 16 * u);
            using (var pen = new Pen(Color.White, 2.5f * u))
            using (var fill = new SolidBrush(LevelColor(s)))
            using (var white = new SolidBrush(Color.White))
            {
                float w = (body.Width - 5 * u) * Math.Max(s.Percent, 5) / 100f;
                g.FillRectangle(fill, body.X + 2.5f * u, body.Y + 2.5f * u, w, body.Height - 5 * u);
                g.DrawRectangle(pen, body.X, body.Y, body.Width, body.Height);
                g.FillRectangle(white, 27.5f * u, 12.5f * u, 3.5f * u, 7 * u);
                if (s.State == ChargeState.Charging) DrawBolt(g, u, 14 * u, 16 * u);
            }
        }

        static void DrawNumber(Graphics g, int size, ControllerStatus s)
        {
            float u = size / 32f;
            Color c = LevelColor(s);
            using (var bg = new SolidBrush(c))
            using (var path = RoundedRect(new RectangleF(0, 0, size, size), 6 * u))
                g.FillPath(bg, path);

            string text = s.Percent >= 100 ? "100" : s.Percent.ToString();
            float fontSize = (text.Length >= 3 ? 13f : 19f) * u;
            using (var font = new Font("Segoe UI", fontSize, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            using (var brush = new SolidBrush(c.GetBrightness() > 0.6f && c.G > 170 ? Color.Black : Color.White))
                g.DrawString(text, font, brush, new RectangleF(0, 1 * u, size, size), fmt);

            if (s.State == ChargeState.Charging)
                using (var y = new SolidBrush(Color.FromArgb(255, 220, 0)))
                    g.FillRectangle(y, 0, size - 4 * u, size, 4 * u);
        }

        static void DrawDisconnected(Graphics g, int size)
        {
            float u = size / 32f;
            using (var pen = new Pen(Color.FromArgb(150, 150, 150), 2.5f * u))
            {
                g.DrawRectangle(pen, 1 * u, 8 * u, 26 * u, 16 * u);
                g.DrawLine(pen, 9 * u, 16 * u, 19 * u, 16 * u);
            }
            using (var b = new SolidBrush(Color.FromArgb(150, 150, 150)))
                g.FillRectangle(b, 27.5f * u, 12.5f * u, 3.5f * u, 7 * u);
        }

        static void DrawBolt(Graphics g, float u, float cx, float cy)
        {
            PointF[] pts = {
                new PointF(cx + 2 * u, cy - 9 * u), new PointF(cx - 5 * u, cy + 1 * u), new PointF(cx, cy + 1 * u),
                new PointF(cx - 2 * u, cy + 9 * u), new PointF(cx + 5 * u, cy - 1 * u), new PointF(cx, cy - 1 * u)
            };
            using (var b = new SolidBrush(Color.FromArgb(255, 220, 0)))
            using (var p = new Pen(Color.Black, 1.2f * u))
            {
                g.FillPolygon(b, pts);
                g.DrawPolygon(p, pts);
            }
        }

        static GraphicsPath RoundedRect(RectangleF r, float radius)
        {
            var p = new GraphicsPath();
            float d = radius * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        // ------------------------------------------------------------ Inicialização com o Windows
        static bool IsStartupEnabled()
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey))
                return k != null && k.GetValue(RunName) != null;
        }

        static void SetStartup(bool enable)
        {
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (enable) k.SetValue(RunName, "\"" + Application.ExecutablePath + "\"");
                else k.DeleteValue(RunName, false);
            }
        }

        protected override void ExitThreadCore()
        {
            timer.Stop();
            tray.Visible = false;
            tray.Dispose();
            if (iconHandle != IntPtr.Zero) DestroyIcon(iconHandle);
            base.ExitThreadCore();
        }
    }

    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            if (args.Length > 0 && args[0] == "--print")
            {
                // Modo diagnóstico: imprime o status e sai
                foreach (ControllerStatus s in Hid.ReadAll())
                    Console.WriteLine(s.Name + " " + s.Id + " [" + (s.Bluetooth ? "BT" : "USB") + "]: " + s.Percent + "% " + s.State);
                return;
            }

            bool created;
            using (var mutex = new Mutex(true, "DualSenseBatteryTray", out created))
            {
                if (!created) return; // já está rodando
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new TrayApp());
            }
        }
    }
}
