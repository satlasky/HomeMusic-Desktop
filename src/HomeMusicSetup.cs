using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

namespace HomeMusicSetup
{
    static class NativeMethods
    {
        [DllImport("dwmapi.dll")]
        public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);
    }

    static class Program
    {
        [STAThread]
        static void Main()
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | SecurityProtocolType.Tls11 | SecurityProtocolType.Tls;
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new SetupForm());
        }
    }

    internal static class Theme
    {
        public static readonly Color BgWindow = Color.FromArgb(11, 19, 15);
        public static readonly Color BgSidebarTop = Color.FromArgb(11, 23, 17);
        public static readonly Color BgSidebarBottom = Color.FromArgb(16, 36, 25);
        public static readonly Color BgFooter = Color.FromArgb(13, 23, 18);
        public static readonly Color BgCard = Color.FromArgb(20, 34, 26);
        public static readonly Color BgInput = Color.FromArgb(13, 23, 17);
        public static readonly Color BorderSubtle = Color.FromArgb(35, 58, 45);
        public static readonly Color BorderActive = Color.FromArgb(30, 215, 96);
        public static readonly Color Accent = Color.FromArgb(30, 215, 96);
        public static readonly Color AccentHover = Color.FromArgb(46, 229, 111);
        public static readonly Color AccentDarkText = Color.FromArgb(9, 18, 12);
        public static readonly Color TextPrimary = Color.FromArgb(241, 247, 243);
        public static readonly Color TextMuted = Color.FromArgb(156, 177, 165);
        public static readonly Color TextDisabled = Color.FromArgb(95, 117, 104);
        public static readonly Color BtnSecondary = Color.FromArgb(26, 44, 34);
        public static readonly Color BtnSecondaryHover = Color.FromArgb(34, 57, 44);
        public static readonly Color BtnDisabled = Color.FromArgb(18, 30, 23);
        public static readonly Color Warn = Color.FromArgb(245, 185, 66);
        public static readonly Color PillOkBg = Color.FromArgb(20, 56, 36);
        public static readonly Color PillWarnBg = Color.FromArgb(56, 44, 18);

        public static GraphicsPath RoundedRect(Rectangle r, int radius)
        {
            GraphicsPath gp = new GraphicsPath();
            int d = radius * 2;
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            if (d <= 0)
            {
                gp.AddRectangle(r);
                return gp;
            }
            gp.AddArc(r.X, r.Y, d, d, 180, 90);
            gp.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            gp.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            gp.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            gp.CloseFigure();
            return gp;
        }
    }

    internal class RoundPanel : Panel
    {
        public int Radius = 10;
        public Color FillColor = Theme.BgCard;
        public Color StrokeColor = Theme.BorderSubtle;

        public RoundPanel()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Color.Transparent;
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            if (Parent != null)
            {
                using (SolidBrush b = new SolidBrush(Parent.BackColor == Color.Transparent ? Theme.BgWindow : Parent.BackColor))
                {
                    e.Graphics.FillRectangle(b, ClientRectangle);
                }
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle rect = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath gp = Theme.RoundedRect(rect, Radius))
            using (SolidBrush fill = new SolidBrush(FillColor))
            using (Pen stroke = new Pen(StrokeColor, 1f))
            {
                e.Graphics.FillPath(fill, gp);
                e.Graphics.DrawPath(stroke, gp);
            }
        }
    }

    internal class ModernButton : Control
    {
        private bool _hover;
        private bool _pressed;

        public bool IsPrimary;
        public int Radius = 8;

        public ModernButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            Size = new Size(130, 36);
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; _pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { _pressed = true; Invalidate(); } base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { _pressed = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnEnabledChanged(EventArgs e) { Cursor = Enabled ? Cursors.Hand : Cursors.Default; Invalidate(); base.OnEnabledChanged(e); }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            Color pbg = Parent != null && Parent.BackColor != Color.Transparent ? Parent.BackColor : Theme.BgWindow;
            using (SolidBrush b = new SolidBrush(pbg)) e.Graphics.FillRectangle(b, ClientRectangle);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            Color bg;
            Color fg;
            Color border;

            if (!Enabled)
            {
                bg = Theme.BtnDisabled;
                fg = Theme.TextDisabled;
                border = Theme.BorderSubtle;
            }
            else if (IsPrimary)
            {
                bg = _pressed ? Theme.Accent : (_hover ? Theme.AccentHover : Theme.Accent);
                fg = Theme.AccentDarkText;
                border = bg;
            }
            else
            {
                bg = _hover ? Theme.BtnSecondaryHover : Theme.BtnSecondary;
                fg = Theme.TextPrimary;
                border = Theme.BorderSubtle;
            }

            Rectangle rect = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath gp = Theme.RoundedRect(rect, Radius))
            using (SolidBrush fill = new SolidBrush(bg))
            using (Pen pen = new Pen(border, 1f))
            {
                e.Graphics.FillPath(fill, gp);
                if (!IsPrimary || !Enabled) e.Graphics.DrawPath(pen, gp);
            }

            TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, fg,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }

    internal class ModernToggle : Control
    {
        private bool _checked;
        public event EventHandler CheckedChanged;

        public bool Checked
        {
            get { return _checked; }
            set
            {
                if (_checked == value) return;
                _checked = value;
                Invalidate();
                if (CheckedChanged != null) CheckedChanged(this, EventArgs.Empty);
            }
        }

        public ModernToggle()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Size = new Size(44, 24);
            Cursor = Cursors.Hand;
        }

        protected override void OnClick(EventArgs e)
        {
            if (!Enabled) return;
            Checked = !Checked;
            base.OnClick(e);
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            Color pbg = Parent != null && Parent.BackColor != Color.Transparent ? Parent.BackColor : Theme.BgCard;
            using (SolidBrush b = new SolidBrush(pbg)) e.Graphics.FillRectangle(b, ClientRectangle);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle track = new Rectangle(1, 2, Width - 3, Height - 5);
            Color trackColor = !Enabled ? Theme.BtnDisabled : (_checked ? Theme.Accent : Color.FromArgb(46, 68, 55));

            using (GraphicsPath gp = Theme.RoundedRect(track, track.Height / 2))
            using (SolidBrush fill = new SolidBrush(trackColor))
            {
                e.Graphics.FillPath(fill, gp);
            }

            int knobSize = track.Height - 4;
            int knobX = _checked ? (track.Right - knobSize - 2) : (track.X + 2);
            Rectangle knob = new Rectangle(knobX, track.Y + 2, knobSize, knobSize);
            using (SolidBrush kb = new SolidBrush(Enabled ? Color.White : Theme.TextMuted))
            {
                e.Graphics.FillEllipse(kb, knob);
            }
        }
    }

    internal class SmoothProgressBar : Control
    {
        private double _current;
        private double _target;
        private readonly System.Windows.Forms.Timer _animTimer;

        public int Value
        {
            get { return (int)Math.Round(_target); }
            set
            {
                _target = Math.Max(0, Math.Min(100, value));
                if (_target < _current) _current = _target;
            }
        }

        public SmoothProgressBar()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Height = 10;
            _animTimer = new System.Windows.Forms.Timer();
            _animTimer.Interval = 20;
            _animTimer.Tick += delegate
            {
                if (Math.Abs(_target - _current) > 0.2)
                {
                    _current += (_target - _current) * 0.22;
                    Invalidate();
                }
                else if (_current != _target)
                {
                    _current = _target;
                    Invalidate();
                }
            };
            _animTimer.Start();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _animTimer.Dispose();
            base.Dispose(disposing);
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            Color pbg = Parent != null && Parent.BackColor != Color.Transparent ? Parent.BackColor : Theme.BgWindow;
            using (SolidBrush b = new SolidBrush(pbg)) e.Graphics.FillRectangle(b, ClientRectangle);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle rect = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath bgPath = Theme.RoundedRect(rect, rect.Height / 2))
            using (SolidBrush bg = new SolidBrush(Theme.BtnSecondary))
            {
                e.Graphics.FillPath(bg, bgPath);
            }

            int fillW = (int)Math.Round((Width - 1) * (_current / 100.0));
            if (fillW >= rect.Height)
            {
                Rectangle fillRect = new Rectangle(0, 0, fillW, Height - 1);
                using (GraphicsPath fPath = Theme.RoundedRect(fillRect, rect.Height / 2))
                using (LinearGradientBrush grad = new LinearGradientBrush(fillRect, Color.FromArgb(24, 185, 84), Theme.AccentHover, 0f))
                {
                    e.Graphics.FillPath(grad, fPath);
                }
            }
        }
    }

    internal class SidebarPanel : Panel
    {
        private readonly Image _logo;
        private readonly string[] _stepTitles = new string[]
        {
            "1. Компоненты",
            "2. Папки и доступ",
            "3. Почта и Discord",
            "4. Установка",
            "5. Готово"
        };

        public int ActiveStep;

        public SidebarPanel(Image logo)
        {
            _logo = logo;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            e.Graphics.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            Rectangle full = new Rectangle(0, 0, Width, Height);
            using (LinearGradientBrush grad = new LinearGradientBrush(full, Theme.BgSidebarTop, Theme.BgSidebarBottom, 90f))
            {
                e.Graphics.FillRectangle(grad, full);
            }
            using (Pen borderPen = new Pen(Theme.BorderSubtle, 1f))
            {
                e.Graphics.DrawLine(borderPen, Width - 1, 0, Width - 1, Height);
            }

            if (_logo != null)
            {
                e.Graphics.DrawImage(_logo, new Rectangle(24, 24, 52, 52));
            }

            using (Font fBrand = new Font("Segoe UI", 13.5f, FontStyle.Bold))
            using (Font fSub = new Font("Segoe UI", 8.5f))
            {
                TextRenderer.DrawText(e.Graphics, "HomeMusic", fBrand, new Rectangle(86, 26, Width - 96, 26), Theme.TextPrimary, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
                TextRenderer.DrawText(e.Graphics, "Desktop v0.1", fSub, new Rectangle(86, 52, Width - 96, 20), Theme.Accent, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
            }

            int y = 112;
            using (Font fStep = new Font("Segoe UI", 9.5f, FontStyle.Regular))
            using (Font fStepActive = new Font("Segoe UI", 9.5f, FontStyle.Bold))
            {
                for (int i = 0; i < _stepTitles.Length; i++)
                {
                    bool isDone = i < ActiveStep;
                    bool isCurrent = i == ActiveStep;

                    if (isCurrent)
                    {
                        using (GraphicsPath pill = Theme.RoundedRect(new Rectangle(14, y - 4, Width - 28, 34), 8))
                        using (SolidBrush pillFill = new SolidBrush(Color.FromArgb(26, 48, 35)))
                        {
                            e.Graphics.FillPath(pillFill, pill);
                        }
                    }

                    Rectangle dotRect = new Rectangle(26, y + 6, 12, 12);
                    if (isDone)
                    {
                        using (SolidBrush b = new SolidBrush(Theme.Accent)) e.Graphics.FillEllipse(b, dotRect);
                    }
                    else if (isCurrent)
                    {
                        using (SolidBrush b = new SolidBrush(Theme.Accent)) e.Graphics.FillEllipse(b, dotRect);
                        using (Pen p = new Pen(Color.FromArgb(120, 30, 215, 96), 3f)) e.Graphics.DrawEllipse(p, dotRect.X - 2, dotRect.Y - 2, 16, 16);
                    }
                    else
                    {
                        using (Pen p = new Pen(Theme.TextDisabled, 1.5f)) e.Graphics.DrawEllipse(p, dotRect);
                    }

                    Color txtColor = isCurrent ? Theme.TextPrimary : (isDone ? Theme.TextMuted : Theme.TextDisabled);
                    TextRenderer.DrawText(e.Graphics, _stepTitles[i], isCurrent ? fStepActive : fStep,
                        new Rectangle(48, y, Width - 62, 26), txtColor, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);

                    y += 42;
                }
            }

            using (Font fBottom = new Font("Segoe UI", 8f))
            {
                TextRenderer.DrawText(e.Graphics, "Navidrome · Хаб · Discord RPC", fBottom,
                    new Rectangle(22, Height - 34, Width - 36, 20), Theme.TextDisabled, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
            }
        }
    }

    public class SetupForm : Form
    {
        private const string ReleaseZipUrl = "https://github.com/satlasky/HomeMusic-Desktop/releases/download/v0.1/HomeMusic-Desktop-v0.1.zip";
        private const string FallbackCoverUrl = "https://raw.githubusercontent.com/justman-1/HomeMusic-public/master/web/public/icons/icon-512.png";
        private const string AppPasswordsUrl = "https://myaccount.google.com/apppasswords";
        private const string DiscordPortalUrl = "https://discord.com/developers/applications";

        private SidebarPanel _sidebar;
        private Panel _contentHost;
        private Panel _footer;
        private ModernButton _btnBack;
        private ModernButton _btnNext;
        private Panel[] _pages;
        private int _stepIndex;

        private Image _logoImg;

        // Environment status controls (Page 0)
        private Label _badgeWsl;
        private Label _badgeGit;
        private Label _badgeDocker;
        private Label _badgeWebView2;
        private Label _lblEnvSummary;
        private ModernButton _btnEnvRefresh;
        private ModernButton _btnInstallPrereqs;

        // Folders & Admin controls (Page 1)
        private TextBox _txtServerDir;
        private TextBox _txtMusicDir;
        private TextBox _txtAdminUser;
        private TextBox _txtAdminPass;
        private RoundPanel _cardFastMode;
        private ModernToggle _tglFastMode;
        private Label _lblFastModeTitle;
        private ModernToggle _tglShortcut;
        private ModernToggle _tglFirewall;

        // Integrations (Page 2)
        private ModernToggle _tglSmtp;
        private TextBox _txtSmtpUser;
        private TextBox _txtSmtpPass;
        private ModernButton _btnTestSmtp;
        private Label _lblSmtpHint;
        private ModernToggle _tglDiscord;
        private TextBox _txtDiscordId;

        // Installing (Page 3)
        private SmoothProgressBar _progressBar;
        private Label _lblProgressPct;
        private Label _lblProgressHeadline;
        private Label[] _stageLabels;
        private LinkLabel _lnkToggleLog;
        private TextBox _txtLog;

        // Done (Page 4)
        private Label _lblDoneCreds;
        private Label _lblDoneLan;
        private ModernButton _btnCopyPass;
        private ModernButton _btnCopyUrls;
        private string _effectiveAdminUser = "";
        private string _effectiveAdminPass = "";

        // State
        private bool _busy;
        private bool _hasWsl;
        private string _resolvedGitExe = "";
        private string _resolvedDockerExe = "";
        private string _resolvedDockerDesktop = "";
        private bool _dockerRunning;
        private bool _dockerStarting;
        private bool _hasWebView2;
        private bool _serverContainersReady;

        private Task<string> _prewarmPayloadTask;
        private readonly object _payloadLock = new object();

        public SetupForm()
        {
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = "HomeMusic Setup — v0.1";
            ClientSize = new Size(860, 560);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Theme.BgWindow;
            ForeColor = Theme.TextPrimary;
            Font = new Font("Segoe UI", 9.5f);

            try
            {
                Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            }
            catch
            {
            }

            _logoImg = LoadEmbeddedLogo();
            BuildLayout();
            ShowStep(0);

            Load += delegate { BeginInitialProbeAndWarmup(); };
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try
            {
                int dark = 1;
                NativeMethods.DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));
            }
            catch
            {
            }
        }

        private static Image LoadEmbeddedLogo()
        {
            try
            {
                Assembly asm = Assembly.GetExecutingAssembly();
                using (Stream st = asm.GetManifestResourceStream("homemusic.png"))
                {
                    if (st != null) return Image.FromStream(st);
                }
                string localPng = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"assets\homemusic.png");
                if (File.Exists(localPng)) return Image.FromFile(localPng);
            }
            catch
            {
            }
            return null;
        }

        private void BuildLayout()
        {
            _sidebar = new SidebarPanel(_logoImg);
            _sidebar.Location = new Point(0, 0);
            _sidebar.Size = new Size(230, 560);
            Controls.Add(_sidebar);

            _footer = new Panel();
            _footer.Location = new Point(230, 496);
            _footer.Size = new Size(630, 64);
            _footer.BackColor = Theme.BgFooter;
            _footer.Paint += delegate(object s, PaintEventArgs ev)
            {
                using (Pen p = new Pen(Theme.BorderSubtle, 1f)) ev.Graphics.DrawLine(p, 0, 0, _footer.Width, 0);
            };
            Controls.Add(_footer);

            _btnBack = new ModernButton();
            _btnBack.Text = "← Назад";
            _btnBack.Location = new Point(28, 14);
            _btnBack.Size = new Size(110, 36);
            _btnBack.Click += delegate { if (!_busy && _stepIndex > 0 && _stepIndex < 3) ShowStep(_stepIndex - 1); };
            _footer.Controls.Add(_btnBack);

            _btnNext = new ModernButton();
            _btnNext.IsPrimary = true;
            _btnNext.Text = "Далее →";
            _btnNext.Location = new Point(452, 14);
            _btnNext.Size = new Size(150, 36);
            _btnNext.Click += OnNextClicked;
            _footer.Controls.Add(_btnNext);

            _contentHost = new Panel();
            _contentHost.Location = new Point(230, 0);
            _contentHost.Size = new Size(630, 496);
            _contentHost.BackColor = Theme.BgWindow;
            Controls.Add(_contentHost);

            _pages = new Panel[5];
            _pages[0] = BuildPageEnv();
            _pages[1] = BuildPageFolders();
            _pages[2] = BuildPageIntegrations();
            _pages[3] = BuildPageInstalling();
            _pages[4] = BuildPageDone();

            foreach (Panel pg in _pages)
            {
                pg.Dock = DockStyle.Fill;
                pg.BackColor = Theme.BgWindow;
                pg.Visible = false;
                _contentHost.Controls.Add(pg);
            }
        }

        private void AddPageHeader(Panel page, string title, string subtitle)
        {
            Label lTitle = new Label();
            lTitle.Text = title;
            lTitle.Font = new Font("Segoe UI", 16f, FontStyle.Bold);
            lTitle.ForeColor = Theme.TextPrimary;
            lTitle.Location = new Point(28, 22);
            lTitle.Size = new Size(574, 32);
            page.Controls.Add(lTitle);

            Label lSub = new Label();
            lSub.Text = subtitle;
            lSub.Font = new Font("Segoe UI", 9.5f);
            lSub.ForeColor = Theme.TextMuted;
            lSub.Location = new Point(28, 56);
            lSub.Size = new Size(574, 22);
            page.Controls.Add(lSub);
        }

        private RoundPanel CreateRoundedInput(Control parent, int x, int y, int w, string initialText, out TextBox innerBox)
        {
            RoundPanel wrap = new RoundPanel();
            wrap.Radius = 8;
            wrap.FillColor = Theme.BgInput;
            wrap.StrokeColor = Theme.BorderSubtle;
            wrap.Location = new Point(x, y);
            wrap.Size = new Size(w, 34);
            parent.Controls.Add(wrap);

            TextBox tb = new TextBox();
            tb.BorderStyle = BorderStyle.None;
            tb.BackColor = Theme.BgInput;
            tb.ForeColor = Theme.TextPrimary;
            tb.Font = new Font("Segoe UI", 9.5f);
            tb.Text = initialText;
            tb.Location = new Point(10, 8);
            tb.Size = new Size(w - 20, 20);
            tb.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            tb.GotFocus += delegate { wrap.StrokeColor = Theme.BorderActive; wrap.Invalidate(); };
            tb.LostFocus += delegate { wrap.StrokeColor = Theme.BorderSubtle; wrap.Invalidate(); };
            tb.EnabledChanged += delegate
            {
                Color c = tb.Enabled ? Theme.BgInput : Theme.BtnDisabled;
                wrap.FillColor = c;
                tb.BackColor = c;
                tb.ForeColor = tb.Enabled ? Theme.TextPrimary : Theme.TextDisabled;
                wrap.Invalidate();
            };
            wrap.Controls.Add(tb);

            innerBox = tb;
            return wrap;
        }

        private Panel BuildPageEnv()
        {
            Panel p = new Panel();
            AddPageHeader(p, "Проверка системы", "Для запуска локального сервера нужны WSL2, Git и Docker Desktop.");

            _badgeWsl = AddEnvRow(p, 96, "WSL2 (Windows Subsystem for Linux)", "Виртуальная среда для запуска контейнеров");
            _badgeGit = AddEnvRow(p, 156, "Git", "Загрузка и обновление исходников сервера");
            _badgeDocker = AddEnvRow(p, 216, "Docker Desktop", "Запуск Navidrome и HomeMusic Hub");
            _badgeWebView2 = AddEnvRow(p, 276, "Microsoft Edge WebView2", "Встроенный движок для окна плеера");

            _lblEnvSummary = new Label();
            _lblEnvSummary.Location = new Point(28, 342);
            _lblEnvSummary.Size = new Size(574, 24);
            _lblEnvSummary.ForeColor = Theme.TextMuted;
            p.Controls.Add(_lblEnvSummary);

            _btnEnvRefresh = new ModernButton();
            _btnEnvRefresh.Text = "Проверить снова";
            _btnEnvRefresh.Location = new Point(28, 376);
            _btnEnvRefresh.Size = new Size(150, 36);
            _btnEnvRefresh.Click += delegate { if (!_busy) BeginInitialProbeAndWarmup(); };
            p.Controls.Add(_btnEnvRefresh);

            _btnInstallPrereqs = new ModernButton();
            _btnInstallPrereqs.Text = "Установить недостающие компоненты";
            _btnInstallPrereqs.Location = new Point(190, 376);
            _btnInstallPrereqs.Size = new Size(270, 36);
            _btnInstallPrereqs.Click += delegate { if (!_busy) InstallPrerequisitesAsync(); };
            p.Controls.Add(_btnInstallPrereqs);

            return p;
        }

        private Label AddEnvRow(Panel parent, int y, string name, string desc)
        {
            RoundPanel row = new RoundPanel();
            row.Location = new Point(28, y);
            row.Size = new Size(574, 50);
            parent.Controls.Add(row);

            Label lName = new Label();
            lName.Text = name;
            lName.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            lName.ForeColor = Theme.TextPrimary;
            lName.Location = new Point(14, 7);
            lName.Size = new Size(370, 19);
            row.Controls.Add(lName);

            Label lDesc = new Label();
            lDesc.Text = desc;
            lDesc.Font = new Font("Segoe UI", 8.5f);
            lDesc.ForeColor = Theme.TextMuted;
            lDesc.Location = new Point(14, 27);
            lDesc.Size = new Size(370, 17);
            row.Controls.Add(lDesc);

            Label badge = new Label();
            badge.Text = "Проверка...";
            badge.Font = new Font("Segoe UI", 8.5f, FontStyle.Bold);
            badge.ForeColor = Theme.TextMuted;
            badge.BackColor = Theme.BtnSecondary;
            badge.TextAlign = ContentAlignment.MiddleCenter;
            badge.Location = new Point(400, 12);
            badge.Size = new Size(160, 26);
            row.Controls.Add(badge);

            return badge;
        }

        private Panel BuildPageFolders()
        {
            Panel p = new Panel();
            AddPageHeader(p, "Папки и доступ", "Выберите диск для хранения сервера и музыки, а также данные первого входа.");

            string defaultDrive = Directory.Exists(@"D:\") ? @"D:\" : @"C:\";

            RoundPanel cardDirs = new RoundPanel();
            cardDirs.Location = new Point(28, 92);
            cardDirs.Size = new Size(574, 108);
            p.Controls.Add(cardDirs);

            Label lSrv = new Label();
            lSrv.Text = "Папка сервера:";
            lSrv.ForeColor = Theme.TextMuted;
            lSrv.Location = new Point(14, 19);
            lSrv.Size = new Size(130, 22);
            cardDirs.Controls.Add(lSrv);

            CreateRoundedInput(cardDirs, 148, 12, 306, Path.Combine(defaultDrive, "HomeMusic"), out _txtServerDir);
            _txtServerDir.TextChanged += delegate { RefreshServerStateHints(); };

            ModernButton bSrv = new ModernButton();
            bSrv.Text = "Выбрать";
            bSrv.Location = new Point(464, 12);
            bSrv.Size = new Size(94, 34);
            bSrv.Click += delegate { BrowseFolder(_txtServerDir, "Выберите папку для сервера и приложения HomeMusic"); };
            cardDirs.Controls.Add(bSrv);

            Label lMus = new Label();
            lMus.Text = "Папка музыки:";
            lMus.ForeColor = Theme.TextMuted;
            lMus.Location = new Point(14, 65);
            lMus.Size = new Size(130, 22);
            cardDirs.Controls.Add(lMus);

            CreateRoundedInput(cardDirs, 148, 58, 306, Path.Combine(defaultDrive, "Music"), out _txtMusicDir);

            ModernButton bMus = new ModernButton();
            bMus.Text = "Выбрать";
            bMus.Location = new Point(464, 58);
            bMus.Size = new Size(94, 34);
            bMus.Click += delegate { BrowseFolder(_txtMusicDir, "Выберите папку для музыкальной библиотеки"); };
            cardDirs.Controls.Add(bMus);

            RoundPanel cardAdmin = new RoundPanel();
            cardAdmin.Location = new Point(28, 212);
            cardAdmin.Size = new Size(574, 96);
            p.Controls.Add(cardAdmin);

            Label lAdm = new Label();
            lAdm.Text = "Администратор (для первого входа в Navidrome):";
            lAdm.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            lAdm.ForeColor = Theme.TextPrimary;
            lAdm.Location = new Point(14, 10);
            lAdm.Size = new Size(544, 20);
            cardAdmin.Controls.Add(lAdm);

            Label lUsr = new Label();
            lUsr.Text = "Логин:";
            lUsr.ForeColor = Theme.TextMuted;
            lUsr.Location = new Point(14, 46);
            lUsr.Size = new Size(56, 22);
            cardAdmin.Controls.Add(lUsr);

            CreateRoundedInput(cardAdmin, 72, 39, 130, "admin", out _txtAdminUser);

            Label lPwd = new Label();
            lPwd.Text = "Пароль:";
            lPwd.ForeColor = Theme.TextMuted;
            lPwd.Location = new Point(214, 46);
            lPwd.Size = new Size(64, 22);
            cardAdmin.Controls.Add(lPwd);

            CreateRoundedInput(cardAdmin, 280, 39, 174, GenerateRandomPassword(14), out _txtAdminPass);

            ModernButton bGen = new ModernButton();
            bGen.Text = "Новый";
            bGen.Location = new Point(464, 39);
            bGen.Size = new Size(94, 34);
            bGen.Click += delegate { _txtAdminPass.Text = GenerateRandomPassword(14); };
            cardAdmin.Controls.Add(bGen);

            // Fast mode card (shown when server is already installed & running)
            _cardFastMode = new RoundPanel();
            _cardFastMode.Location = new Point(28, 320);
            _cardFastMode.Size = new Size(574, 52);
            _cardFastMode.Visible = false;
            p.Controls.Add(_cardFastMode);

            _tglFastMode = new ModernToggle();
            _tglFastMode.Location = new Point(14, 14);
            _tglFastMode.Checked = true;
            _cardFastMode.Controls.Add(_tglFastMode);

            _lblFastModeTitle = new Label();
            _lblFastModeTitle.Text = "Сервер уже запущен — быстро обновить только плеер (< 2 сек)";
            _lblFastModeTitle.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            _lblFastModeTitle.ForeColor = Theme.Accent;
            _lblFastModeTitle.Location = new Point(68, 15);
            _lblFastModeTitle.Size = new Size(492, 22);
            _lblFastModeTitle.Cursor = Cursors.Hand;
            _lblFastModeTitle.Click += delegate { _tglFastMode.Checked = !_tglFastMode.Checked; };
            _cardFastMode.Controls.Add(_lblFastModeTitle);

            // Bottom options
            _tglShortcut = AddOptionToggleRow(p, 386, "Создать ярлык HomeMusic на рабочем столе", true);
            _tglFirewall = AddOptionToggleRow(p, 424, "Открыть доступ с телефона в Wi-Fi (порты 4533 и 8080, права Admin)", false);

            return p;
        }

        private ModernToggle AddOptionToggleRow(Panel parent, int y, string text, bool initial)
        {
            ModernToggle tgl = new ModernToggle();
            tgl.Location = new Point(28, y);
            tgl.Checked = initial;
            parent.Controls.Add(tgl);

            Label lbl = new Label();
            lbl.Text = text;
            lbl.ForeColor = Theme.TextPrimary;
            lbl.Location = new Point(82, y + 2);
            lbl.Size = new Size(520, 22);
            lbl.Cursor = Cursors.Hand;
            lbl.Click += delegate { tgl.Checked = !tgl.Checked; };
            parent.Controls.Add(lbl);
            return tgl;
        }

        private Panel BuildPageIntegrations()
        {
            Panel p = new Panel();
            AddPageHeader(p, "Почта и Discord", "Необязательные настройки — можно включить сейчас или добавить позже.");

            // Card A: Gmail SMTP
            RoundPanel cardSmtp = new RoundPanel();
            cardSmtp.Location = new Point(28, 92);
            cardSmtp.Size = new Size(574, 190);
            p.Controls.Add(cardSmtp);

            _tglSmtp = new ModernToggle();
            _tglSmtp.Location = new Point(16, 14);
            cardSmtp.Controls.Add(_tglSmtp);

            Label lSmtp = new Label();
            lSmtp.Text = "Вход по одноразовому коду на почту (Gmail)";
            lSmtp.Font = new Font("Segoe UI", 10f, FontStyle.Bold);
            lSmtp.ForeColor = Theme.TextPrimary;
            lSmtp.Location = new Point(70, 14);
            lSmtp.Size = new Size(310, 24);
            lSmtp.Cursor = Cursors.Hand;
            lSmtp.Click += delegate { _tglSmtp.Checked = !_tglSmtp.Checked; };
            cardSmtp.Controls.Add(lSmtp);

            LinkLabel lnkGmail = new LinkLabel();
            lnkGmail.Text = "Создать пароль прилож. ↗";
            lnkGmail.LinkColor = Theme.Accent;
            lnkGmail.ActiveLinkColor = Color.White;
            lnkGmail.TextAlign = ContentAlignment.MiddleRight;
            lnkGmail.Location = new Point(382, 14);
            lnkGmail.Size = new Size(176, 22);
            lnkGmail.Click += delegate { ShowGmailHelp(); };
            cardSmtp.Controls.Add(lnkGmail);

            Label lMail = new Label();
            lMail.Text = "Почта Gmail:";
            lMail.ForeColor = Theme.TextMuted;
            lMail.Location = new Point(16, 59);
            lMail.Size = new Size(135, 22);
            cardSmtp.Controls.Add(lMail);
            CreateRoundedInput(cardSmtp, 156, 52, 402, "", out _txtSmtpUser);

            Label lAppPwd = new Label();
            lAppPwd.Text = "Пароль прилож.:";
            lAppPwd.ForeColor = Theme.TextMuted;
            lAppPwd.Location = new Point(16, 105);
            lAppPwd.Size = new Size(135, 22);
            cardSmtp.Controls.Add(lAppPwd);
            CreateRoundedInput(cardSmtp, 156, 98, 280, "", out _txtSmtpPass);

            _btnTestSmtp = new ModernButton();
            _btnTestSmtp.Text = "Проверить";
            _btnTestSmtp.Location = new Point(446, 98);
            _btnTestSmtp.Size = new Size(112, 34);
            _btnTestSmtp.Enabled = false;
            _btnTestSmtp.Click += delegate { if (!_busy) TestGmailButtonAsync(); };
            cardSmtp.Controls.Add(_btnTestSmtp);

            _lblSmtpHint = new Label();
            _lblSmtpHint.Text = "Нужен 16-буквенный пароль приложения Google (обычный пароль от почты не подойдёт)";
            _lblSmtpHint.Font = new Font("Segoe UI", 8.5f);
            _lblSmtpHint.ForeColor = Theme.TextMuted;
            _lblSmtpHint.Location = new Point(16, 144);
            _lblSmtpHint.Size = new Size(542, 34);
            cardSmtp.Controls.Add(_lblSmtpHint);

            _tglSmtp.CheckedChanged += delegate
            {
                _txtSmtpUser.Enabled = _tglSmtp.Checked;
                _txtSmtpPass.Enabled = _tglSmtp.Checked;
                _btnTestSmtp.Enabled = _tglSmtp.Checked;
                if (!_tglSmtp.Checked)
                {
                    _lblSmtpHint.Text = "Нужен 16-буквенный пароль приложения Google (обычный пароль от почты не подойдёт)";
                    _lblSmtpHint.ForeColor = Theme.TextMuted;
                }
            };
            _txtSmtpUser.Enabled = false;
            _txtSmtpPass.Enabled = false;

            // Card B: Discord RPC
            RoundPanel cardDisc = new RoundPanel();
            cardDisc.Location = new Point(28, 300);
            cardDisc.Size = new Size(574, 122);
            p.Controls.Add(cardDisc);

            _tglDiscord = new ModernToggle();
            _tglDiscord.Location = new Point(16, 16);
            cardDisc.Controls.Add(_tglDiscord);

            Label lDisc = new Label();
            lDisc.Text = "Показывать треки в Discord (как Spotify)";
            lDisc.Font = new Font("Segoe UI", 10f, FontStyle.Bold);
            lDisc.ForeColor = Theme.TextPrimary;
            lDisc.Location = new Point(70, 16);
            lDisc.Size = new Size(324, 24);
            lDisc.Cursor = Cursors.Hand;
            lDisc.Click += delegate { _tglDiscord.Checked = !_tglDiscord.Checked; };
            cardDisc.Controls.Add(lDisc);

            LinkLabel lnkDisc = new LinkLabel();
            lnkDisc.Text = "Создать App ID ↗";
            lnkDisc.LinkColor = Theme.Accent;
            lnkDisc.ActiveLinkColor = Color.White;
            lnkDisc.TextAlign = ContentAlignment.MiddleRight;
            lnkDisc.Location = new Point(396, 16);
            lnkDisc.Size = new Size(162, 22);
            lnkDisc.Click += delegate { ShowDiscordHelp(); };
            cardDisc.Controls.Add(lnkDisc);

            Label lAppId = new Label();
            lAppId.Text = "Application ID:";
            lAppId.ForeColor = Theme.TextMuted;
            lAppId.Location = new Point(16, 66);
            lAppId.Size = new Size(135, 22);
            cardDisc.Controls.Add(lAppId);
            CreateRoundedInput(cardDisc, 156, 59, 400, "", out _txtDiscordId);

            _tglDiscord.CheckedChanged += delegate { _txtDiscordId.Enabled = _tglDiscord.Checked; };
            _txtDiscordId.Enabled = false;

            return p;
        }

        private Panel BuildPageInstalling()
        {
            Panel p = new Panel();
            AddPageHeader(p, "Установка HomeMusic", "Пожалуйста, не закрывайте окно до завершения.");

            _lblProgressHeadline = new Label();
            _lblProgressHeadline.Text = "Подготовка...";
            _lblProgressHeadline.Font = new Font("Segoe UI", 10.5f, FontStyle.Bold);
            _lblProgressHeadline.ForeColor = Theme.TextPrimary;
            _lblProgressHeadline.Location = new Point(28, 98);
            _lblProgressHeadline.Size = new Size(490, 24);
            p.Controls.Add(_lblProgressHeadline);

            _lblProgressPct = new Label();
            _lblProgressPct.Text = "0%";
            _lblProgressPct.Font = new Font("Segoe UI", 10.5f, FontStyle.Bold);
            _lblProgressPct.ForeColor = Theme.Accent;
            _lblProgressPct.TextAlign = ContentAlignment.MiddleRight;
            _lblProgressPct.Location = new Point(522, 98);
            _lblProgressPct.Size = new Size(80, 24);
            p.Controls.Add(_lblProgressPct);

            _progressBar = new SmoothProgressBar();
            _progressBar.Location = new Point(28, 128);
            _progressBar.Size = new Size(574, 12);
            p.Controls.Add(_progressBar);

            RoundPanel cardStages = new RoundPanel();
            cardStages.Location = new Point(28, 156);
            cardStages.Size = new Size(574, 142);
            p.Controls.Add(cardStages);

            string[] stageNames = new string[]
            {
                "○  Подготовка файлов и запуск Docker Desktop",
                "○  Настройка и запуск музыкального сервера",
                "○  Установка плеера HomeMusic.exe и ярлыка",
                "○  Проверка запуска и конфигурации"
            };
            _stageLabels = new Label[stageNames.Length];
            for (int i = 0; i < stageNames.Length; i++)
            {
                Label sl = new Label();
                sl.Text = stageNames[i];
                sl.ForeColor = Theme.TextMuted;
                sl.Location = new Point(16, 14 + i * 30);
                sl.Size = new Size(540, 24);
                cardStages.Controls.Add(sl);
                _stageLabels[i] = sl;
            }

            _lnkToggleLog = new LinkLabel();
            _lnkToggleLog.Text = "Показать подробный журнал ▾";
            _lnkToggleLog.LinkColor = Theme.TextMuted;
            _lnkToggleLog.ActiveLinkColor = Theme.TextPrimary;
            _lnkToggleLog.Location = new Point(28, 310);
            _lnkToggleLog.Size = new Size(250, 20);
            _lnkToggleLog.Click += delegate
            {
                _txtLog.Visible = !_txtLog.Visible;
                _lnkToggleLog.Text = _txtLog.Visible ? "Скрыть подробный журнал ▴" : "Показать подробный журнал ▾";
            };
            p.Controls.Add(_lnkToggleLog);

            _txtLog = new TextBox();
            _txtLog.Multiline = true;
            _txtLog.ReadOnly = true;
            _txtLog.ScrollBars = ScrollBars.Vertical;
            _txtLog.BackColor = Theme.BgInput;
            _txtLog.ForeColor = Theme.TextMuted;
            _txtLog.BorderStyle = BorderStyle.FixedSingle;
            _txtLog.Font = new Font("Consolas", 8.5f);
            _txtLog.Location = new Point(28, 336);
            _txtLog.Size = new Size(574, 144);
            _txtLog.Visible = false;
            p.Controls.Add(_txtLog);

            return p;
        }

        private Panel BuildPageDone()
        {
            Panel p = new Panel();
            AddPageHeader(p, "HomeMusic установлен!", "Сервер и настольное приложение готовы к работе.");

            RoundPanel cardInfo = new RoundPanel();
            cardInfo.Location = new Point(28, 96);
            cardInfo.Size = new Size(574, 178);
            p.Controls.Add(cardInfo);

            _lblDoneCreds = new Label();
            _lblDoneCreds.Font = new Font("Segoe UI", 9.5f);
            _lblDoneCreds.ForeColor = Theme.TextPrimary;
            _lblDoneCreds.Location = new Point(16, 14);
            _lblDoneCreds.Size = new Size(542, 74);
            cardInfo.Controls.Add(_lblDoneCreds);

            _lblDoneLan = new Label();
            _lblDoneLan.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
            _lblDoneLan.ForeColor = Theme.Accent;
            _lblDoneLan.Location = new Point(16, 94);
            _lblDoneLan.Size = new Size(542, 24);
            cardInfo.Controls.Add(_lblDoneLan);

            _btnCopyPass = new ModernButton();
            _btnCopyPass.Text = "Скопировать пароль";
            _btnCopyPass.Location = new Point(16, 128);
            _btnCopyPass.Size = new Size(206, 34);
            _btnCopyPass.Click += delegate { CopyAdminPassword(_btnCopyPass); };
            cardInfo.Controls.Add(_btnCopyPass);

            _btnCopyUrls = new ModernButton();
            _btnCopyUrls.Text = "Скопировать адреса";
            _btnCopyUrls.Location = new Point(234, 128);
            _btnCopyUrls.Size = new Size(206, 34);
            _btnCopyUrls.Click += delegate { CopyServerUrls(_btnCopyUrls); };
            cardInfo.Controls.Add(_btnCopyUrls);

            RoundPanel cardNext = new RoundPanel();
            cardNext.Location = new Point(28, 290);
            cardNext.Size = new Size(574, 108);
            p.Controls.Add(cardNext);

            Label lNext = new Label();
            lNext.Text = "1) Создайте аккаунт в Navidrome (логин и пароль выше)   →   2) Запустите HomeMusic";
            lNext.ForeColor = Theme.TextMuted;
            lNext.Location = new Point(16, 14);
            lNext.Size = new Size(542, 24);
            cardNext.Controls.Add(lNext);

            ModernButton btnNav = new ModernButton();
            btnNav.Text = "1. Открыть Navidrome (4533)";
            btnNav.Location = new Point(16, 48);
            btnNav.Size = new Size(236, 40);
            btnNav.Click += delegate { Process.Start(new ProcessStartInfo("http://localhost:4533") { UseShellExecute = true }); };
            cardNext.Controls.Add(btnNav);

            ModernButton btnApp = new ModernButton();
            btnApp.IsPrimary = true;
            btnApp.Text = "2. Запустить HomeMusic";
            btnApp.Location = new Point(268, 48);
            btnApp.Size = new Size(290, 40);
            btnApp.Click += delegate { LaunchDesktopApp(); };
            cardNext.Controls.Add(btnApp);

            return p;
        }

        private void ShowStep(int idx)
        {
            _stepIndex = idx;
            for (int i = 0; i < _pages.Length; i++)
            {
                _pages[i].Visible = (i == idx);
            }
            _sidebar.ActiveStep = idx;
            _sidebar.Invalidate();

            if (idx == 0)
            {
                _btnBack.Visible = false;
                _btnNext.Visible = true;
                _btnNext.Text = "Далее →";
                _btnNext.Enabled = !_busy && _hasWsl && !string.IsNullOrEmpty(_resolvedGitExe) && !string.IsNullOrEmpty(_resolvedDockerExe);
            }
            else if (idx == 1)
            {
                _btnBack.Visible = true;
                _btnNext.Visible = true;
                _btnNext.Text = "Далее →";
                _btnNext.Enabled = !_busy;
                RefreshServerStateHints();
            }
            else if (idx == 2)
            {
                _btnBack.Visible = true;
                _btnNext.Visible = true;
                _btnNext.Text = "Установить →";
                _btnNext.Enabled = !_busy;
                PrefillPublicDiscordIdIfAny();
            }
            else if (idx == 3)
            {
                _btnBack.Visible = false;
                _btnNext.Visible = false;
            }
            else if (idx == 4)
            {
                _btnBack.Visible = false;
                _btnNext.Visible = true;
                _btnNext.Text = "Закрыть";
                _btnNext.Enabled = true;
            }
        }

        private async void OnNextClicked(object sender, EventArgs e)
        {
            if (_busy) return;
            if (_stepIndex == 0)
            {
                ShowStep(1);
            }
            else if (_stepIndex == 1)
            {
                string s = _txtServerDir.Text.Trim();
                string m = _txtMusicDir.Text.Trim();
                if (string.IsNullOrEmpty(s) || string.IsNullOrEmpty(m))
                {
                    MessageBox.Show("Укажите папку сервера и папку музыки.", "HomeMusic", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                if (string.IsNullOrWhiteSpace(_txtAdminUser.Text) || string.IsNullOrEmpty(_txtAdminPass.Text))
                {
                    MessageBox.Show("Укажите логин и пароль администратора.", "HomeMusic", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                ShowStep(2);
            }
            else if (_stepIndex == 2)
            {
                if (_tglDiscord.Checked && string.IsNullOrWhiteSpace(_txtDiscordId.Text))
                {
                    MessageBox.Show("Вставьте Discord Application ID или выключите переключатель.", "HomeMusic", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                if (_tglSmtp.Checked)
                {
                    string u = _txtSmtpUser.Text.Trim();
                    string pass = (_txtSmtpPass.Text ?? "").Replace(" ", "").Trim();
                    if (string.IsNullOrEmpty(u) || string.IsNullOrEmpty(pass))
                    {
                        MessageBox.Show("Заполните почту Gmail и 16-буквенный пароль приложения или выключите переключатель.", "HomeMusic", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }

                    _busy = true;
                    _btnNext.Enabled = false;
                    _btnBack.Enabled = false;
                    _btnTestSmtp.Enabled = false;
                    _btnNext.Text = "Проверка Gmail...";
                    _lblSmtpHint.Text = "Проверяю подключение к smtp.gmail.com...";
                    _lblSmtpHint.ForeColor = Theme.TextMuted;

                    string smtpErr = "";
                    bool ok = await Task.Run(delegate { return VerifyGmailSmtp(u, pass, out smtpErr); });

                    _busy = false;
                    _btnNext.Text = "Установить →";
                    _btnNext.Enabled = true;
                    _btnBack.Enabled = true;
                    _btnTestSmtp.Enabled = _tglSmtp.Checked;

                    if (!ok)
                    {
                        if (smtpErr.StartsWith("AUTH_REJECTED:"))
                        {
                            _lblSmtpHint.Text = "✗ Gmail отклонил пароль. Нужен 16-буквенный пароль приложения (myaccount.google.com/apppasswords).";
                            _lblSmtpHint.ForeColor = Theme.Warn;
                            DialogResult openHelp = MessageBox.Show(
                                "Gmail не принял логин или пароль!\n\n" +
                                "Обычный пароль от почты Gmail НЕ работает в сторонних приложениях.\n" +
                                "Нужен специальный 16-буквенный «Пароль приложения» Google:\n" +
                                "1) Включите двухэтапную проверку Google\n" +
                                "2) Создайте пароль на странице App Passwords и вставьте 16 букв.\n\n" +
                                "Открыть страницу создания пароля приложения сейчас?",
                                "Ошибка входа в Gmail SMTP", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                            if (openHelp == DialogResult.Yes) Process.Start(new ProcessStartInfo(AppPasswordsUrl) { UseShellExecute = true });
                            return;
                        }
                        _lblSmtpHint.Text = "Не удалось проверить Gmail: " + smtpErr;
                        _lblSmtpHint.ForeColor = Theme.Warn;
                        DialogResult cont = MessageBox.Show(
                            "Не удалось проверить подключение к smtp.gmail.com:\n" + smtpErr + "\n\nПродолжить установку с этими данными?",
                            "Проверка Gmail", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                        if (cont != DialogResult.Yes) return;
                    }
                    else
                    {
                        _lblSmtpHint.Text = "✓ Вход в Gmail SMTP проверен и работает!";
                        _lblSmtpHint.ForeColor = Theme.Accent;
                    }
                }
                StartInstallAsync();
            }
            else if (_stepIndex == 4)
            {
                Close();
            }
        }

        private async void TestGmailButtonAsync()
        {
            string u = _txtSmtpUser.Text.Trim();
            string pass = (_txtSmtpPass.Text ?? "").Replace(" ", "").Trim();
            if (string.IsNullOrEmpty(u) || string.IsNullOrEmpty(pass))
            {
                _lblSmtpHint.Text = "Введите адрес Gmail и 16-буквенный пароль приложения.";
                _lblSmtpHint.ForeColor = Theme.Warn;
                return;
            }
            _btnTestSmtp.Enabled = false;
            _btnTestSmtp.Text = "Проверка...";
            _lblSmtpHint.Text = "Подключаюсь к smtp.gmail.com...";
            _lblSmtpHint.ForeColor = Theme.TextMuted;
            string err = "";
            bool ok = await Task.Run(delegate { return VerifyGmailSmtp(u, pass, out err); });
            if (IsDisposed) return;
            _btnTestSmtp.Text = "Проверить";
            _btnTestSmtp.Enabled = _tglSmtp.Checked;
            if (ok)
            {
                _lblSmtpHint.Text = "✓ Отлично! Gmail принял пароль приложения — отправка кодов будет работать.";
                _lblSmtpHint.ForeColor = Theme.Accent;
            }
            else if (err.StartsWith("AUTH_REJECTED:"))
            {
                _lblSmtpHint.Text = "✗ Gmail отклонил пароль (код 535). Используйте 16-буквенный «Пароль приложения», не обычный пароль.";
                _lblSmtpHint.ForeColor = Theme.Warn;
            }
            else
            {
                _lblSmtpHint.Text = "✗ Ошибка подключения к Gmail: " + err;
                _lblSmtpHint.ForeColor = Theme.Warn;
            }
        }

        private async void BeginInitialProbeAndWarmup()
        {
            _btnEnvRefresh.Enabled = false;
            _btnInstallPrereqs.Enabled = false;
            if (_stepIndex == 0) _btnNext.Enabled = false;
            _lblEnvSummary.Text = "Проверяю установленные компоненты...";

            // Pre-download release zip payload silently in background while user inspects Step 1-2
            lock (_payloadLock)
            {
                if (_prewarmPayloadTask == null)
                {
                    _prewarmPayloadTask = Task.Run(delegate { return EnsurePayloadDirectory(); });
                }
            }

            await Task.Run(delegate
            {
                ProbeEnvironment();
                // If Docker Desktop is installed on disk but stopped, start it quietly in background now!
                if (!_dockerRunning && !string.IsNullOrEmpty(_resolvedDockerDesktop))
                {
                    _dockerStarting = true;
                    try { Process.Start(new ProcessStartInfo(_resolvedDockerDesktop) { UseShellExecute = true }); } catch { }
                }
            });

            UpdateEnvPageUi();

            if (_dockerStarting && !_dockerRunning)
            {
                await Task.Run(delegate
                {
                    for (int i = 0; i < 45; i++)
                    {
                        Thread.Sleep(1500);
                        string dummy;
                        if (RunProcessCapture(_resolvedDockerExe, "info", 3000, out dummy) == 0)
                        {
                            _dockerRunning = true;
                            _dockerStarting = false;
                            CheckExistingServerRunning();
                            break;
                        }
                    }
                    _dockerStarting = false;
                });
                UpdateEnvPageUi();
            }
        }

        private void UpdateEnvPageUi()
        {
            if (IsDisposed) return;

            SetBadge(_badgeWsl, _hasWsl ? "Готов" : "Не установлен", _hasWsl);
            SetBadge(_badgeGit, !string.IsNullOrEmpty(_resolvedGitExe) ? "Найден" : "Не найден", !string.IsNullOrEmpty(_resolvedGitExe));
            if (_dockerRunning)
            {
                SetBadge(_badgeDocker, "Запущен", true);
            }
            else if (_dockerStarting)
            {
                SetBadge(_badgeDocker, "Запускается...", true);
            }
            else if (!string.IsNullOrEmpty(_resolvedDockerExe))
            {
                SetBadge(_badgeDocker, "Выключен", true);
            }
            else
            {
                SetBadge(_badgeDocker, "Не установлен", false);
            }
            SetBadge(_badgeWebView2, _hasWebView2 ? "Готов" : "Отсутствует", _hasWebView2);

            bool coreReady = _hasWsl && !string.IsNullOrEmpty(_resolvedGitExe) && !string.IsNullOrEmpty(_resolvedDockerExe);
            bool anyMissing = !coreReady || !_hasWebView2;

            _btnEnvRefresh.Enabled = !_busy;
            _btnInstallPrereqs.Visible = anyMissing;
            _btnInstallPrereqs.Enabled = !_busy && anyMissing;

            if (coreReady && _hasWebView2)
            {
                _lblEnvSummary.Text = "Все компоненты на месте — нажмите «Далее →»!";
                _lblEnvSummary.ForeColor = Theme.Accent;
            }
            else if (coreReady)
            {
                _lblEnvSummary.Text = "Основные компоненты готовы. WebView2 можно доустановить кнопкой ниже.";
                _lblEnvSummary.ForeColor = Theme.Warn;
            }
            else
            {
                _lblEnvSummary.Text = "Установите недостающие компоненты кнопкой ниже, затем продолжите.";
                _lblEnvSummary.ForeColor = Theme.Warn;
            }

            if (_stepIndex == 0)
            {
                _btnNext.Enabled = !_busy && coreReady;
            }
        }

        private static void SetBadge(Label lbl, string text, bool ok)
        {
            lbl.Text = text;
            lbl.ForeColor = ok ? Theme.Accent : Theme.Warn;
            lbl.BackColor = ok ? Theme.PillOkBg : Theme.PillWarnBg;
        }

        private void ProbeEnvironment()
        {
            _hasWsl = false;
            try
            {
                string outWsl;
                if (RunProcessCapture("wsl.exe", "--status", 4000, out outWsl) == 0) _hasWsl = true;
            }
            catch
            {
            }

            _resolvedGitExe = FindExe("git.exe", new string[]
            {
                @"D:\Git\cmd\git.exe",
                @"C:\Program Files\Git\cmd\git.exe",
                @"C:\Program Files (x86)\Git\cmd\git.exe"
            });

            _resolvedDockerExe = FindExe("docker.exe", new string[]
            {
                @"D:\Docker\Docker\resources\bin\docker.exe",
                @"C:\Program Files\Docker\Docker\resources\bin\docker.exe"
            });

            _resolvedDockerDesktop = FirstExisting(new string[]
            {
                @"D:\Docker\Docker\Docker Desktop.exe",
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Docker\Docker\Docker Desktop.exe")
            });

            _dockerRunning = false;
            if (!string.IsNullOrEmpty(_resolvedDockerExe))
            {
                string dummy;
                _dockerRunning = RunProcessCapture(_resolvedDockerExe, "info", 4000, out dummy) == 0;
            }

            _hasWebView2 = CheckWebView2Installed();
            CheckExistingServerRunning();
        }

        private void CheckExistingServerRunning()
        {
            _serverContainersReady = false;
            try
            {
                string sDir = _txtServerDir != null ? _txtServerDir.Text.Trim() : "";
                if (!string.IsNullOrEmpty(sDir)
                    && File.Exists(Path.Combine(sDir, "docker-compose.yml"))
                    && File.Exists(Path.Combine(sDir, ".env"))
                    && _dockerRunning
                    && !string.IsNullOrEmpty(_resolvedDockerExe))
                {
                    string outPs;
                    int rc = RunProcessCaptureInDir(_resolvedDockerExe, "compose ps --status running -q", sDir, 4000, out outPs);
                    if (rc == 0 && !string.IsNullOrEmpty(outPs.Trim()))
                    {
                        _serverContainersReady = true;
                    }
                }
            }
            catch
            {
            }
        }

        private void RefreshServerStateHints()
        {
            if (_cardFastMode == null || _txtServerDir == null) return;
            string sDir = _txtServerDir.Text.Trim();
            bool hasEnv = !string.IsNullOrEmpty(sDir) && File.Exists(Path.Combine(sDir, ".env")) && File.Exists(Path.Combine(sDir, "docker-compose.yml"));
            _cardFastMode.Visible = hasEnv;
            if (hasEnv)
            {
                _lblFastModeTitle.Text = _serverContainersReady
                    ? "Сервер уже работает — быстро обновить только плеер (< 2 сек)"
                    : "Сервер уже настроен — пропустить пересборку образов если возможно";
            }
        }

        private void PrefillPublicDiscordIdIfAny()
        {
            if (!string.IsNullOrWhiteSpace(_txtDiscordId.Text)) return;
            try
            {
                string cfgPath = Path.Combine(_txtServerDir.Text.Trim(), @"desktop-app\homemusic.json");
                if (!File.Exists(cfgPath)) return;
                JavaScriptSerializer ser = new JavaScriptSerializer();
                Dictionary<string, object> d = ser.DeserializeObject(File.ReadAllText(cfgPath, Encoding.UTF8)) as Dictionary<string, object>;
                if (d != null && d.ContainsKey("discordClientId") && d["discordClientId"] is string)
                {
                    string id = ((string)d["discordClientId"]).Trim();
                    if (!string.IsNullOrEmpty(id))
                    {
                        _txtDiscordId.Text = id;
                        _tglDiscord.Checked = true;
                    }
                }
            }
            catch
            {
            }
        }

        private async void InstallPrerequisitesAsync()
        {
            _busy = true;
            _btnEnvRefresh.Enabled = false;
            _btnInstallPrereqs.Enabled = false;
            _btnNext.Enabled = false;
            _lblEnvSummary.Text = "Запущена установка недостающих компонентов...";
            _lblEnvSummary.ForeColor = Theme.TextMuted;

            try
            {
                string targetRoot = Path.GetPathRoot(_txtServerDir.Text.Trim());
                if (string.IsNullOrEmpty(targetRoot)) targetRoot = @"C:\";
                bool nonC = !targetRoot.StartsWith("C:", StringComparison.OrdinalIgnoreCase);

                StringBuilder ps = new StringBuilder();
                ps.AppendLine("$ErrorActionPreference = 'Continue'");
                if (!_hasWsl)
                {
                    ps.AppendLine("Write-Host '=== Установка WSL2 ==='");
                    ps.AppendLine("wsl --install --no-distribution");
                }
                if (string.IsNullOrEmpty(_resolvedGitExe))
                {
                    ps.AppendLine("Write-Host '=== Установка Git ==='");
                    if (nonC) ps.AppendLine("winget install --id Git.Git --exact --accept-source-agreements --accept-package-agreements --location \"" + Path.Combine(targetRoot, "Git") + "\"");
                    else ps.AppendLine("winget install --id Git.Git --exact --accept-source-agreements --accept-package-agreements");
                }
                if (!_hasWebView2)
                {
                    ps.AppendLine("Write-Host '=== Установка Edge WebView2 Runtime ==='");
                    ps.AppendLine("winget install --id Microsoft.EdgeWebView2Runtime --exact --accept-source-agreements --accept-package-agreements");
                }
                if (string.IsNullOrEmpty(_resolvedDockerExe))
                {
                    ps.AppendLine("Write-Host '=== Установка Docker Desktop ==='");
                    if (nonC)
                    {
                        string instPath = Path.Combine(Path.GetTempPath(), "DockerDesktopInstaller.exe");
                        ps.AppendLine("curl.exe -fL -o '" + instPath + "' 'https://desktop.docker.com/win/main/amd64/Docker%20Desktop%20Installer.exe'");
                        ps.AppendLine("if ($LASTEXITCODE -eq 0) {");
                        ps.AppendLine("  Start-Process -Wait -FilePath '" + instPath + "' -ArgumentList 'install','--accept-license','--backend=wsl-2','--installation-dir=" + Path.Combine(targetRoot, @"Docker\Docker") + "','--wsl-default-data-root=" + Path.Combine(targetRoot, @"Docker\wsl") + "'");
                        ps.AppendLine("  Remove-Item '" + instPath + "' -Force -ErrorAction SilentlyContinue");
                        ps.AppendLine("}");
                    }
                    else
                    {
                        ps.AppendLine("winget install --id Docker.DockerDesktop --exact --accept-source-agreements --accept-package-agreements");
                    }
                }
                ps.AppendLine("Write-Host ''");
                ps.AppendLine("Write-Host 'Готово! Если Windows запросила перезагрузку для WSL2 — перезагрузите ПК.'");
                ps.AppendLine("Read-Host 'Нажмите Enter для возврата в мастер'");

                string tempPs = Path.Combine(Path.GetTempPath(), "hm_prereqs_" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".ps1");
                File.WriteAllText(tempPs, ps.ToString(), new UTF8Encoding(true));

                await Task.Run(delegate
                {
                    ProcessStartInfo psi = new ProcessStartInfo();
                    psi.FileName = "powershell.exe";
                    psi.Arguments = "-NoProfile -ExecutionPolicy Bypass -File \"" + tempPs + "\"";
                    psi.Verb = "runas";
                    psi.UseShellExecute = true;
                    using (Process p = Process.Start(psi))
                    {
                        if (p != null) p.WaitForExit();
                    }
                    try { File.Delete(tempPs); } catch { }
                    ProbeEnvironment();
                });
            }
            catch (Exception ex)
            {
                MessageBox.Show("Не удалось установить компоненты:\n" + ex.Message, "HomeMusic Setup", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally
            {
                _busy = false;
                UpdateEnvPageUi();
            }
        }

        private void SetInstallStage(int stageIdx, int pct, string headline)
        {
            if (IsDisposed) return;
            if (InvokeRequired)
            {
                BeginInvoke((Action<int, int, string>)SetInstallStage, stageIdx, pct, headline);
                return;
            }
            _progressBar.Value = pct;
            _lblProgressPct.Text = pct + "%";
            _lblProgressHeadline.Text = headline;

            string[] baseTexts = new string[]
            {
                "Подготовка файлов и запуск Docker Desktop",
                "Настройка и запуск музыкального сервера",
                "Установка плеера HomeMusic.exe и ярлыка",
                "Проверка запуска и конфигурации"
            };
            for (int i = 0; i < _stageLabels.Length; i++)
            {
                if (i < stageIdx)
                {
                    _stageLabels[i].Text = "✓  " + baseTexts[i];
                    _stageLabels[i].ForeColor = Theme.Accent;
                }
                else if (i == stageIdx)
                {
                    _stageLabels[i].Text = "●  " + baseTexts[i];
                    _stageLabels[i].ForeColor = Theme.TextPrimary;
                }
                else
                {
                    _stageLabels[i].Text = "○  " + baseTexts[i];
                    _stageLabels[i].ForeColor = Theme.TextMuted;
                }
            }
        }

        private void AppendLog(string line)
        {
            if (IsDisposed || string.IsNullOrEmpty(line)) return;
            if (InvokeRequired)
            {
                BeginInvoke((Action<string>)AppendLog, line);
                return;
            }
            _txtLog.AppendText(line + Environment.NewLine);
        }

        private async void StartInstallAsync()
        {
            string serverDir = _txtServerDir.Text.Trim();
            string musicDir = _txtMusicDir.Text.Trim();
            string adminUser = _txtAdminUser.Text.Trim();
            string adminPass = _txtAdminPass.Text;
            bool useSmtp = _tglSmtp.Checked;
            string smtpUser = useSmtp ? _txtSmtpUser.Text.Trim() : "";
            string smtpPass = useSmtp ? (_txtSmtpPass.Text ?? "").Replace(" ", "").Trim() : "";
            bool useDiscord = _tglDiscord.Checked;
            string discordId = useDiscord ? _txtDiscordId.Text.Trim() : "";
            bool createShortcut = _tglShortcut.Checked;
            bool openFirewall = _tglFirewall.Checked;
            bool fastSkipDocker = _cardFastMode.Visible && _tglFastMode.Checked;
            bool envExistedBefore = File.Exists(Path.Combine(serverDir, ".env"));

            _busy = true;
            _txtLog.Clear();
            ShowStep(3);

            try
            {
                // Stage 0: Payload + Docker Desktop
                SetInstallStage(0, 12, "Подготовка файлов и проверка Docker...");
                string payloadDir = await _prewarmPayloadTask;
                AppendLog("Файлы готовы: " + payloadDir);

                if (!_dockerRunning && !string.IsNullOrEmpty(_resolvedDockerDesktop))
                {
                    SetInstallStage(0, 22, "Ожидание запуска Docker Desktop...");
                    await Task.Run(delegate
                    {
                        for (int i = 0; i < 80; i++)
                        {
                            string dummy;
                            if (RunProcessCapture(_resolvedDockerExe, "info", 4000, out dummy) == 0)
                            {
                                _dockerRunning = true;
                                return;
                            }
                            Thread.Sleep(1500);
                        }
                        throw new Exception("Docker Desktop не запустился вовремя. Откройте его вручную и повторите.");
                    });
                }

                // Firewall if requested
                if (openFirewall)
                {
                    AppendLog("Открываю порты 4533 и 8080 (Private)...");
                    try
                    {
                        string fwCmd = "-NoProfile -Command \"New-NetFirewallRule -DisplayName 'HomeMusic Navidrome (4533)' -Direction Inbound -Protocol TCP -LocalPort 4533 -Action Allow -Profile Private -ErrorAction SilentlyContinue | Out-Null; New-NetFirewallRule -DisplayName 'HomeMusic Hub (8080)' -Direction Inbound -Protocol TCP -LocalPort 8080 -Action Allow -Profile Private -ErrorAction SilentlyContinue | Out-Null\"";
                        ProcessStartInfo fwPsi = new ProcessStartInfo("powershell.exe", fwCmd);
                        fwPsi.Verb = "runas";
                        fwPsi.UseShellExecute = true;
                        fwPsi.WindowStyle = ProcessWindowStyle.Hidden;
                        using (Process p = Process.Start(fwPsi)) { if (p != null) p.WaitForExit(); }
                    }
                    catch (Exception fwEx)
                    {
                        AppendLog("Предупреждение брандмауэра: " + fwEx.Message);
                    }
                }

                // Stage 1: Server install / fast update
                SetInstallStage(1, 45, fastSkipDocker ? "Быстрое обновление параметров сервера..." : "Запуск музыкального сервера HomeMusic...");
                await Task.Run(delegate
                {
                    string installPs = Path.Combine(payloadDir, @"scripts\install-server.ps1");
                    if (!File.Exists(installPs)) installPs = Path.Combine(payloadDir, "install-server.ps1");

                    bool envExisted = envExistedBefore;
                    StringBuilder script = new StringBuilder();
                    script.AppendLine("[Console]::OutputEncoding = [System.Text.Encoding]::UTF8");
                    script.Append("$p = @{ ServerDir = ").Append(PsQuote(serverDir));
                    script.Append("; MusicDir = ").Append(PsQuote(musicDir));
                    script.Append("; AdminUser = ").Append(PsQuote(adminUser));
                    script.Append("; AdminPassword = ").Append(PsQuote(adminPass));
                    if (useSmtp)
                    {
                        script.Append("; SmtpUser = ").Append(PsQuote(smtpUser));
                        script.Append("; SmtpPassword = ").Append(PsQuote(smtpPass));
                        if (envExisted) script.Append("; UpdateSmtp = $true");
                    }
                    if (fastSkipDocker) script.Append("; SkipDockerIfRunning = $true");
                    script.AppendLine(" }");
                    script.AppendLine("& " + PsQuote(installPs) + " @p");
                    script.AppendLine("if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }");

                    string runner = Path.Combine(Path.GetTempPath(), "hm_run_" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".ps1");
                    File.WriteAllText(runner, script.ToString(), new UTF8Encoding(true));
                    try
                    {
                        int exitCode = RunProcessStreaming("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -File \"" + runner + "\"");
                        if (exitCode != 0) throw new Exception("Ошибка установки сервера (код " + exitCode + "). Откройте подробный журнал ниже.");
                    }
                    finally
                    {
                        try { File.Delete(runner); } catch { }
                    }
                });

                // Stage 2: Fast desktop-app copy (already carries embedded icon, zero csc rebuild delay)
                SetInstallStage(2, 82, "Копирование плеера HomeMusic.exe и создание ярлыка...");
                string desktopAppDir = Path.Combine(serverDir, "desktop-app");
                await Task.Run(delegate
                {
                    StopRunningDesktopApp();
                    Directory.CreateDirectory(desktopAppDir);

                    string[] binaries = new string[]
                    {
                        "HomeMusic.exe",
                        "Microsoft.Web.WebView2.Core.dll",
                        "Microsoft.Web.WebView2.WinForms.dll",
                        "WebView2Loader.dll"
                    };
                    foreach (string name in binaries)
                    {
                        string src = Path.Combine(payloadDir, name);
                        if (!File.Exists(src)) throw new Exception("Не найден файл: " + name);
                        File.Copy(src, Path.Combine(desktopAppDir, name), true);
                    }

                    // Keep original PNG untouched inside desktop-app\assets
                    string pngSrc = Path.Combine(payloadDir, @"assets\homemusic.png");
                    if (File.Exists(pngSrc))
                    {
                        string dstAssets = Path.Combine(desktopAppDir, "assets");
                        Directory.CreateDirectory(dstAssets);
                        File.Copy(pngSrc, Path.Combine(dstAssets, "homemusic.png"), true);
                    }

                    string srcCs = Path.Combine(payloadDir, @"src\HomeMusicApp.cs");
                    if (File.Exists(srcCs)) File.Copy(srcCs, Path.Combine(desktopAppDir, "HomeMusicApp.cs"), true);

                    JavaScriptSerializer ser = new JavaScriptSerializer();
                    StringBuilder jsonSb = new StringBuilder();
                    jsonSb.AppendLine("{");
                    jsonSb.Append("  \"serverDir\": ").Append(ser.Serialize(serverDir)).AppendLine(",");
                    jsonSb.Append("  \"hubUrl\": ").Append(ser.Serialize("http://localhost:8080/")).AppendLine(",");
                    jsonSb.Append("  \"dockerExe\": ").Append(ser.Serialize(!string.IsNullOrEmpty(_resolvedDockerExe) ? _resolvedDockerExe : "docker")).AppendLine(",");
                    jsonSb.Append("  \"dockerDesktopExe\": ").Append(ser.Serialize(_resolvedDockerDesktop ?? "")).AppendLine(",");
                    jsonSb.Append("  \"discordClientId\": ").Append(ser.Serialize(discordId)).AppendLine(",");
                    jsonSb.Append("  \"fallbackCoverUrl\": ").Append(ser.Serialize(FallbackCoverUrl)).AppendLine();
                    jsonSb.AppendLine("}");
                    File.WriteAllText(Path.Combine(desktopAppDir, "homemusic.json"), jsonSb.ToString(), new UTF8Encoding(false));

                    if (createShortcut)
                    {
                        string exeTarget = Path.Combine(desktopAppDir, "HomeMusic.exe");
                        string lnkPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "HomeMusic.lnk");
                        CreateShortcut(lnkPath, exeTarget, desktopAppDir);
                    }
                });

                // Stage 3: Health verification
                SetInstallStage(3, 95, "Проверка готовности сервера...");
                await Task.Run(delegate { WaitForHubBrief(); });
                SetInstallStage(4, 100, "Готово!");

                string lanIp = GetLocalLanIp();
                string envFilePath = Path.Combine(serverDir, ".env");
                _effectiveAdminUser = envExistedBefore ? (ReadEnvValue(envFilePath, "NAVIDROME_ADMIN_USER") ?? adminUser) : adminUser;
                _effectiveAdminPass = envExistedBefore ? (ReadEnvValue(envFilePath, "NAVIDROME_ADMIN_PASSWORD") ?? adminPass) : adminPass;
                _btnCopyPass.Text = "Скопировать пароль";
                _btnCopyUrls.Text = "Скопировать адреса";

                _lblDoneCreds.Text = string.Format(
                    "Папка сервера: {0}\r\nПапка музыки: {1}\r\nЛогин Navidrome: {2}   |   Пароль: {3}{4}",
                    serverDir, musicDir, _effectiveAdminUser, _effectiveAdminPass,
                    envExistedBefore ? " (из .env)" : "");
                _lblDoneLan.Text = !string.IsNullOrEmpty(lanIp)
                    ? string.Format("Для телефона (Android APK): http://{0}:4533 и http://{0}:8080", lanIp)
                    : "Адреса на ПК: http://localhost:4533 и http://localhost:8080";

                if (IsDisposed) return;
                _busy = false;
                ShowStep(4);
            }
            catch (Exception ex)
            {
                _busy = false;
                _lblProgressHeadline.Text = "Ошибка установки: " + ex.Message;
                _lblProgressHeadline.ForeColor = Theme.Warn;
                _txtLog.Visible = true;
                _lnkToggleLog.Text = "Скрыть подробный журнал ▴";
                _btnBack.Visible = true;
                _btnBack.Enabled = true;
                MessageBox.Show("Не удалось завершить установку:\n" + ex.Message, "HomeMusic Setup", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private string EnsurePayloadDirectory()
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            if (HasLocalPayload(baseDir)) return baseDir;

            string parentDir = Directory.GetParent(baseDir.TrimEnd('\\')) != null
                ? Directory.GetParent(baseDir.TrimEnd('\\')).FullName
                : "";
            if (!string.IsNullOrEmpty(parentDir) && HasLocalPayload(parentDir)) return parentDir;

            string cacheRoot = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                @"HomeMusicSetup\payload\v0.1.5");
            if (HasLocalPayload(cacheRoot)) return cacheRoot;

            string tmpZip = Path.Combine(Path.GetTempPath(), "HomeMusic-Desktop-v0.1_" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".zip");
            if (Directory.Exists(cacheRoot)) Directory.Delete(cacheRoot, true);
            Directory.CreateDirectory(cacheRoot);

            using (WebClient wc = new WebClient())
            {
                wc.Headers.Add("User-Agent", "HomeMusicSetup/0.1");
                wc.DownloadFile(ReleaseZipUrl, tmpZip);
            }
            ZipFile.ExtractToDirectory(tmpZip, cacheRoot);
            try { File.Delete(tmpZip); } catch { }

            if (!HasLocalPayload(cacheRoot))
            {
                throw new Exception("В скачанном архиве не найдены файлы установки.");
            }
            return cacheRoot;
        }

        private static bool HasLocalPayload(string dir)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return false;
            return File.Exists(Path.Combine(dir, "HomeMusic.exe"))
                && File.Exists(Path.Combine(dir, @"scripts\install-server.ps1"));
        }

        private static void WaitForHubBrief()
        {
            for (int i = 0; i < 15; i++)
            {
                try
                {
                    HttpWebRequest req = (HttpWebRequest)WebRequest.Create("http://localhost:8080/healthz");
                    req.Timeout = 1000;
                    req.Proxy = null;
                    using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                    {
                        if (resp.StatusCode == HttpStatusCode.OK) return;
                    }
                }
                catch
                {
                }
                Thread.Sleep(1000);
            }
        }

        private static void StopRunningDesktopApp()
        {
            bool killed = false;
            foreach (Process p in Process.GetProcessesByName("HomeMusic"))
            {
                try { p.Kill(); p.WaitForExit(1500); killed = true; } catch { }
            }
            if (killed) Thread.Sleep(350);
        }

        private void LaunchDesktopApp()
        {
            string exePath = Path.Combine(_txtServerDir.Text.Trim(), @"desktop-app\HomeMusic.exe");
            if (File.Exists(exePath))
            {
                Process.Start(new ProcessStartInfo(exePath)
                {
                    WorkingDirectory = Path.GetDirectoryName(exePath),
                    UseShellExecute = true
                });
            }
        }

        private void CopyAdminPassword(ModernButton btn)
        {
            string pwd = !string.IsNullOrEmpty(_effectiveAdminPass) ? _effectiveAdminPass : _txtAdminPass.Text;
            Clipboard.SetText(pwd);
            btn.Text = "Пароль скопирован ✓";
        }

        private void CopyServerUrls(ModernButton btn)
        {
            string lan = GetLocalLanIp();
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("Navidrome: http://localhost:4533");
            sb.AppendLine("Hub: http://localhost:8080");
            if (!string.IsNullOrEmpty(lan))
            {
                sb.AppendLine(string.Format("Android LAN: http://{0}:4533 | http://{0}:8080", lan));
            }
            Clipboard.SetText(sb.ToString());
            btn.Text = "Адреса скопированы ✓";
        }

        private static string ReadEnvValue(string envPath, string key)
        {
            try
            {
                if (!File.Exists(envPath)) return null;
                string prefix = key + "=";
                foreach (string rawLine in File.ReadAllLines(envPath, Encoding.UTF8))
                {
                    string line = rawLine.Trim();
                    if (line.StartsWith(prefix, StringComparison.Ordinal))
                    {
                        string v = line.Substring(prefix.Length).Trim();
                        return string.IsNullOrEmpty(v) ? null : v;
                    }
                }
            }
            catch
            {
            }
            return null;
        }

        private static bool VerifyGmailSmtp(string user, string appPass, out string reason)
        {
            reason = "";
            try
            {
                using (TcpClient tcp = new TcpClient())
                {
                    IAsyncResult ar = tcp.BeginConnect("smtp.gmail.com", 587, null, null);
                    if (!ar.AsyncWaitHandle.WaitOne(5000, false))
                    {
                        reason = "TIMEOUT: нет ответа от smtp.gmail.com:587";
                        return false;
                    }
                    tcp.EndConnect(ar);
                    tcp.ReceiveTimeout = 6000;
                    tcp.SendTimeout = 6000;

                    NetworkStream ns = tcp.GetStream();
                    if (!ReadSmtpReply(ns).StartsWith("220"))
                    {
                        reason = "Неожиданное приветствие smtp.gmail.com";
                        return false;
                    }
                    SendSmtpLine(ns, "EHLO localhost");
                    if (!ReadSmtpReply(ns).StartsWith("250"))
                    {
                        reason = "Ошибка EHLO";
                        return false;
                    }
                    SendSmtpLine(ns, "STARTTLS");
                    if (!ReadSmtpReply(ns).StartsWith("220"))
                    {
                        reason = "Сервер не принял STARTTLS";
                        return false;
                    }

                    using (System.Net.Security.SslStream ssl = new System.Net.Security.SslStream(ns, false))
                    {
                        ssl.AuthenticateAsClient("smtp.gmail.com");
                        SendSmtpLine(ssl, "EHLO localhost");
                        if (!ReadSmtpReply(ssl).StartsWith("250"))
                        {
                            reason = "Ошибка TLS EHLO";
                            return false;
                        }
                        SendSmtpLine(ssl, "AUTH LOGIN");
                        if (!ReadSmtpReply(ssl).StartsWith("334"))
                        {
                            reason = "Ошибка AUTH LOGIN";
                            return false;
                        }
                        SendSmtpLine(ssl, Convert.ToBase64String(Encoding.UTF8.GetBytes(user)));
                        if (!ReadSmtpReply(ssl).StartsWith("334"))
                        {
                            reason = "AUTH_REJECTED: неверный логин Gmail";
                            return false;
                        }
                        SendSmtpLine(ssl, Convert.ToBase64String(Encoding.UTF8.GetBytes(appPass)));
                        string authReply = ReadSmtpReply(ssl);
                        try { SendSmtpLine(ssl, "QUIT"); } catch { }
                        if (authReply.StartsWith("235"))
                        {
                            return true;
                        }
                        reason = "AUTH_REJECTED: " + authReply;
                        return false;
                    }
                }
            }
            catch (Exception ex)
            {
                reason = ex.Message;
                return false;
            }
        }

        private static void SendSmtpLine(Stream s, string cmd)
        {
            byte[] data = Encoding.ASCII.GetBytes(cmd + "\r\n");
            s.Write(data, 0, data.Length);
            s.Flush();
        }

        private static string ReadSmtpReply(Stream s)
        {
            StringBuilder full = new StringBuilder();
            StringBuilder line = new StringBuilder();
            string last = "";
            int b;
            while ((b = s.ReadByte()) != -1)
            {
                if (b == '\r') continue;
                if (b == '\n')
                {
                    last = line.ToString();
                    full.AppendLine(last);
                    line.Length = 0;
                    if (last.Length >= 4 && char.IsDigit(last[0]) && char.IsDigit(last[1]) && char.IsDigit(last[2]) && last[3] == ' ')
                    {
                        break;
                    }
                }
                else
                {
                    line.Append((char)b);
                }
            }
            return string.IsNullOrEmpty(last) ? line.ToString() : last;
        }

        private void BrowseFolder(TextBox target, string desc)
        {
            using (FolderBrowserDialog fbd = new FolderBrowserDialog())
            {
                fbd.Description = desc;
                if (Directory.Exists(target.Text)) fbd.SelectedPath = target.Text;
                if (fbd.ShowDialog(this) == DialogResult.OK) target.Text = fbd.SelectedPath;
            }
        }

        private void ShowGmailHelp()
        {
            DialogResult res = MessageBox.Show(
                "1. Включите двухэтапную проверку в Google-аккаунте.\n" +
                "2. Создайте пароль приложения (16 букв) на странице App Passwords.\n" +
                "3. Вставьте адрес Gmail и пароль приложения.\n\n" +
                "Открыть страницу Google App Passwords?",
                "Настройка входа по почте", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
            if (res == DialogResult.Yes) Process.Start(new ProcessStartInfo(AppPasswordsUrl) { UseShellExecute = true });
        }

        private void ShowDiscordHelp()
        {
            DialogResult res = MessageBox.Show(
                "1. Откройте Discord Developer Portal и нажмите New Application.\n" +
                "2. Назовите его HomeMusic.\n" +
                "3. В General Information нажмите Copy под Application ID и вставьте сюда.\n\n" +
                "Открыть Discord Developer Portal?",
                "Настройка Discord", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
            if (res == DialogResult.Yes) Process.Start(new ProcessStartInfo(DiscordPortalUrl) { UseShellExecute = true });
        }

        private static bool CheckWebView2Installed()
        {
            string[] regPaths = new string[]
            {
                @"SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}",
                @"SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}"
            };
            foreach (string p in regPaths)
            {
                try
                {
                    using (RegistryKey k = Registry.LocalMachine.OpenSubKey(p)) { if (k != null && !string.IsNullOrEmpty(k.GetValue("pv") as string)) return true; }
                    using (RegistryKey k = Registry.CurrentUser.OpenSubKey(p)) { if (k != null && !string.IsNullOrEmpty(k.GetValue("pv") as string)) return true; }
                }
                catch { }
            }
            return false;
        }

        private int RunProcessStreaming(string exe, string args)
        {
            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = exe;
            psi.Arguments = args;
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.StandardOutputEncoding = Encoding.UTF8;
            psi.StandardErrorEncoding = Encoding.UTF8;

            using (Process p = new Process())
            {
                p.StartInfo = psi;
                p.OutputDataReceived += delegate(object s, DataReceivedEventArgs ev) { if (ev.Data != null) AppendLog(ev.Data); };
                p.ErrorDataReceived += delegate(object s, DataReceivedEventArgs ev) { if (ev.Data != null) AppendLog(ev.Data); };
                p.Start();
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                p.WaitForExit();
                return p.ExitCode;
            }
        }

        private static int RunProcessCapture(string exe, string args, int timeoutMs, out string output)
        {
            return RunProcessCaptureInDir(exe, args, "", timeoutMs, out output);
        }

        private static int RunProcessCaptureInDir(string exe, string args, string workDir, int timeoutMs, out string output)
        {
            output = "";
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = exe;
                psi.Arguments = args;
                if (!string.IsNullOrEmpty(workDir)) psi.WorkingDirectory = workDir;
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                using (Process p = Process.Start(psi))
                {
                    output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
                    if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } return -1; }
                    return p.ExitCode;
                }
            }
            catch { return -1; }
        }

        private static string FindExe(string name, string[] candidates)
        {
            string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (string dir in pathEnv.Split(';'))
            {
                if (string.IsNullOrWhiteSpace(dir)) continue;
                try
                {
                    string full = Path.Combine(dir.Trim(), name);
                    if (File.Exists(full)) return full;
                }
                catch { }
            }
            return FirstExisting(candidates);
        }

        private static string FirstExisting(string[] candidates)
        {
            foreach (string c in candidates) { if (!string.IsNullOrEmpty(c) && File.Exists(c)) return c; }
            return "";
        }

        private static string PsQuote(string s)
        {
            return "'" + (s ?? "").Replace("'", "''") + "'";
        }

        private static string GenerateRandomPassword(int length)
        {
            const string chars = "abcdefghijkmnopqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ23456789";
            byte[] buf = new byte[length];
            using (RandomNumberGenerator rng = RandomNumberGenerator.Create()) rng.GetBytes(buf);
            char[] result = new char[length];
            for (int i = 0; i < length; i++) result[i] = chars[buf[i] % chars.Length];
            return new string(result);
        }

        private static string GetLocalLanIp()
        {
            try
            {
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    string desc = (ni.Description ?? "").ToLowerInvariant();
                    if (desc.Contains("hyper-v") || desc.Contains("virtual") || desc.Contains("wsl")) continue;
                    foreach (UnicastIPAddressInformation ua in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(ua.Address))
                        {
                            string ip = ua.Address.ToString();
                            if (!ip.StartsWith("169.254.")) return ip;
                        }
                    }
                }
            }
            catch { }
            return "";
        }

        private static void CreateShortcut(string lnkPath, string targetPath, string workDir)
        {
            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            object shell = Activator.CreateInstance(shellType);
            object sc = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnkPath });
            Type scType = sc.GetType();
            scType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, sc, new object[] { targetPath });
            scType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, sc, new object[] { workDir });
            scType.InvokeMember("Description", BindingFlags.SetProperty, null, sc, new object[] { "HomeMusic — настольное приложение" });
            scType.InvokeMember("IconLocation", BindingFlags.SetProperty, null, sc, new object[] { targetPath + ",0" });
            scType.InvokeMember("Save", BindingFlags.InvokeMethod, null, sc, null);
        }
    }
}
