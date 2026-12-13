using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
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

    public class SetupForm : Form
    {
        private const string ReleaseZipUrl = "https://github.com/satlasky/HomeMusic-Desktop/releases/download/v0.1/HomeMusic-Desktop-v0.1.zip";
        private const string FallbackCoverUrl = "https://raw.githubusercontent.com/justman-1/HomeMusic-public/master/web/public/icons/icon-512.png";
        private const string AppPasswordsUrl = "https://myaccount.google.com/apppasswords";
        private const string DiscordPortalUrl = "https://discord.com/developers/applications";

        private readonly Color BgColor = Color.FromArgb(14, 24, 18);
        private readonly Color CardColor = Color.FromArgb(22, 36, 28);
        private readonly Color InputColor = Color.FromArgb(16, 26, 20);
        private readonly Color BorderColor = Color.FromArgb(42, 68, 52);
        private readonly Color AccentColor = Color.FromArgb(30, 215, 96);
        private readonly Color TextColor = Color.FromArgb(240, 246, 242);
        private readonly Color MutedColor = Color.FromArgb(165, 184, 172);
        private readonly Color WarnColor = Color.FromArgb(245, 185, 66);

        private Label _lblWsl;
        private Label _lblGit;
        private Label _lblDocker;
        private Label _lblWebView2;
        private Button _btnRefreshEnv;
        private Button _btnFixPrereqs;

        private TextBox _txtServerDir;
        private TextBox _txtMusicDir;
        private TextBox _txtAdminUser;
        private TextBox _txtAdminPass;
        private Button _btnGenPass;

        private CheckBox _chkSmtp;
        private TextBox _txtSmtpUser;
        private TextBox _txtSmtpPass;

        private CheckBox _chkDiscord;
        private TextBox _txtDiscordId;

        private CheckBox _chkShortcut;
        private CheckBox _chkFirewall;

        private Button _btnInstall;
        private ProgressBar _progress;
        private Label _lblStatus;
        private TextBox _txtLog;

        private Panel _pnlDone;
        private Label _lblLanInfo;
        private Button _btnCopyCreds;
        private Button _btnOpenNavidrome;
        private Button _btnLaunchApp;

        private bool _busy;
        private string _resolvedGitExe = "";
        private string _resolvedDockerExe = "";
        private string _resolvedDockerDesktop = "";
        private bool _hasWsl;
        private bool _dockerRunning;
        private bool _hasWebView2;

        public SetupForm()
        {
            Text = "HomeMusic Desktop — Установка (v0.1)";
            Size = new Size(720, 760);
            MinimumSize = new Size(680, 640);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = BgColor;
            ForeColor = TextColor;
            Font = new Font("Segoe UI", 9.5f);

            try
            {
                string localIco = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "homemusic.ico");
                if (File.Exists(localIco)) Icon = new Icon(localIco);
                else Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            }
            catch
            {
            }

            BuildUi();
            Load += delegate { RefreshEnvironmentAsync(); };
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

        private void BuildUi()
        {
            Panel root = new Panel();
            root.Dock = DockStyle.Fill;
            root.AutoScroll = true;
            root.Padding = new Padding(16);
            Controls.Add(root);

            int y = 12;
            int w = 668;

            Label title = new Label();
            title.Text = "HomeMusic Desktop — Быстрая установка";
            title.Font = new Font("Segoe UI", 15f, FontStyle.Bold);
            title.ForeColor = TextColor;
            title.Location = new Point(16, y);
            title.Size = new Size(w, 30);
            root.Controls.Add(title);
            y += 32;

            Label sub = new Label();
            sub.Text = "Установит музыкальный сервер (Navidrome + Хаб), ПК-плеер с системным треем и статус трека в Discord.";
            sub.ForeColor = MutedColor;
            sub.Location = new Point(16, y);
            sub.Size = new Size(w, 22);
            root.Controls.Add(sub);
            y += 30;

            // Card 1: Environment check
            Panel cardEnv = CreateCard(16, y, w, 92, root);
            AddCardTitle(cardEnv, "1. Проверка компонентов Windows", 12, 8);

            _lblWsl = CreateBadgeLabel(cardEnv, "WSL2: проверка...", 12, 34, 155);
            _lblGit = CreateBadgeLabel(cardEnv, "Git: проверка...", 172, 34, 150);
            _lblDocker = CreateBadgeLabel(cardEnv, "Docker: проверка...", 326, 34, 195);
            _lblWebView2 = CreateBadgeLabel(cardEnv, "WebView2: проверка...", 525, 34, 135);

            _btnRefreshEnv = CreateSecondaryButton("Проверить снова", 12, 58, 135, 26);
            _btnRefreshEnv.Click += delegate { if (!_busy) RefreshEnvironmentAsync(); };
            cardEnv.Controls.Add(_btnRefreshEnv);

            _btnFixPrereqs = CreateSecondaryButton("Доустановить недостающие компоненты", 155, 58, 285, 26);
            _btnFixPrereqs.Click += delegate { if (!_busy) InstallPrerequisitesAsync(); };
            cardEnv.Controls.Add(_btnFixPrereqs);

            Label lblPrereqNote = new Label();
            lblPrereqNote.Text = "(Потребуются права администратора)";
            lblPrereqNote.ForeColor = MutedColor;
            lblPrereqNote.Font = new Font("Segoe UI", 8.5f);
            lblPrereqNote.Location = new Point(448, 63);
            lblPrereqNote.Size = new Size(212, 18);
            cardEnv.Controls.Add(lblPrereqNote);

            y += 100;

            // Card 2: Folders
            Panel cardDir = CreateCard(16, y, w, 94, root);
            AddCardTitle(cardDir, "2. Куда установить", 12, 8);

            string defaultDrive = Directory.Exists(@"D:\") ? @"D:\" : @"C:\";
            AddFieldLabel(cardDir, "Папка сервера и приложения:", 12, 34, 200);
            _txtServerDir = CreateTextBox(215, 31, 345, Path.Combine(defaultDrive, "HomeMusic"));
            cardDir.Controls.Add(_txtServerDir);
            Button btnBrowseSrv = CreateSecondaryButton("Обзор...", 568, 30, 86, 25);
            btnBrowseSrv.Click += delegate { BrowseFolder(_txtServerDir, "Выберите папку для HomeMusic"); };
            cardDir.Controls.Add(btnBrowseSrv);

            AddFieldLabel(cardDir, "Папка для музыки:", 12, 63, 200);
            _txtMusicDir = CreateTextBox(215, 60, 345, Path.Combine(defaultDrive, "Music"));
            cardDir.Controls.Add(_txtMusicDir);
            Button btnBrowseMus = CreateSecondaryButton("Обзор...", 568, 59, 86, 25);
            btnBrowseMus.Click += delegate { BrowseFolder(_txtMusicDir, "Выберите папку для вашей музыки"); };
            cardDir.Controls.Add(btnBrowseMus);

            y += 102;

            // Card 3: Admin account
            Panel cardAdmin = CreateCard(16, y, w, 88, root);
            AddCardTitle(cardAdmin, "3. Аккаунт администратора (для первого входа в Navidrome)", 12, 8);

            AddFieldLabel(cardAdmin, "Логин:", 12, 35, 58);
            _txtAdminUser = CreateTextBox(72, 32, 175, "admin");
            cardAdmin.Controls.Add(_txtAdminUser);

            AddFieldLabel(cardAdmin, "Пароль:", 262, 35, 62);
            _txtAdminPass = CreateTextBox(326, 32, 215, GenerateRandomPassword(14));
            cardAdmin.Controls.Add(_txtAdminPass);

            _btnGenPass = CreateSecondaryButton("Сгенерировать", 548, 31, 106, 25);
            _btnGenPass.Click += delegate { _txtAdminPass.Text = GenerateRandomPassword(14); };
            cardAdmin.Controls.Add(_btnGenPass);

            Label lblAdminTip = new Label();
            lblAdminTip.Text = "Если сервер уже установлен, существующий пароль и ключи в .env останутся без изменений.";
            lblAdminTip.ForeColor = MutedColor;
            lblAdminTip.Font = new Font("Segoe UI", 8.5f);
            lblAdminTip.Location = new Point(12, 62);
            lblAdminTip.Size = new Size(642, 18);
            cardAdmin.Controls.Add(lblAdminTip);

            y += 96;

            // Card 4: Gmail SMTP
            Panel cardSmtp = CreateCard(16, y, w, 98, root);
            _chkSmtp = CreateCheckBox("4. Включить вход и регистрацию по почте (Gmail SMTP — по желанию)", 12, 8, 495, false);
            cardSmtp.Controls.Add(_chkSmtp);

            LinkLabel lnkGmail = CreateLinkLabel("Где взять пароль? (1 мин)", 510, 10, 146);
            lnkGmail.Click += delegate { ShowGmailHelp(); };
            cardSmtp.Controls.Add(lnkGmail);

            AddFieldLabel(cardSmtp, "Почта Gmail:", 12, 37, 110);
            _txtSmtpUser = CreateTextBox(126, 34, 528, "");
            cardSmtp.Controls.Add(_txtSmtpUser);

            AddFieldLabel(cardSmtp, "Пароль прилож.:", 12, 66, 110);
            _txtSmtpPass = CreateTextBox(126, 63, 528, "");
            cardSmtp.Controls.Add(_txtSmtpPass);

            _chkSmtp.CheckedChanged += delegate
            {
                _txtSmtpUser.Enabled = _chkSmtp.Checked;
                _txtSmtpPass.Enabled = _chkSmtp.Checked;
            };
            _txtSmtpUser.Enabled = false;
            _txtSmtpPass.Enabled = false;

            y += 106;

            // Card 5: Discord Rich Presence
            Panel cardDiscord = CreateCard(16, y, w, 70, root);
            _chkDiscord = CreateCheckBox("5. Показывать треки в статусе Discord (как у Spotify)", 12, 8, 445, false);
            cardDiscord.Controls.Add(_chkDiscord);

            LinkLabel lnkDiscord = CreateLinkLabel("Создать Application ID", 498, 10, 158);
            lnkDiscord.Click += delegate { ShowDiscordHelp(); };
            cardDiscord.Controls.Add(lnkDiscord);

            AddFieldLabel(cardDiscord, "Discord App ID:", 12, 38, 110);
            _txtDiscordId = CreateTextBox(126, 35, 528, "");
            cardDiscord.Controls.Add(_txtDiscordId);

            _chkDiscord.CheckedChanged += delegate { _txtDiscordId.Enabled = _chkDiscord.Checked; };
            _txtDiscordId.Enabled = false;

            y += 78;

            // Options + Primary Install Button
            _chkShortcut = CreateCheckBox("Создать ярлык HomeMusic на рабочем столе", 16, y, 320, true);
            root.Controls.Add(_chkShortcut);

            _chkFirewall = CreateCheckBox("Открыть доступ с телефона в Wi-Fi (брандмауэр, Admin)", 342, y, 345, false);
            root.Controls.Add(_chkFirewall);
            y += 28;

            _btnInstall = new Button();
            _btnInstall.Text = "Установить HomeMusic";
            _btnInstall.Location = new Point(16, y);
            _btnInstall.Size = new Size(w, 38);
            _btnInstall.FlatStyle = FlatStyle.Flat;
            _btnInstall.FlatAppearance.BorderSize = 0;
            _btnInstall.BackColor = AccentColor;
            _btnInstall.ForeColor = Color.FromArgb(10, 18, 12);
            _btnInstall.Font = new Font("Segoe UI", 11f, FontStyle.Bold);
            _btnInstall.Cursor = Cursors.Hand;
            _btnInstall.Click += delegate { if (!_busy) StartInstallAsync(); };
            root.Controls.Add(_btnInstall);
            y += 46;

            _progress = new ProgressBar();
            _progress.Location = new Point(16, y);
            _progress.Size = new Size(w, 12);
            _progress.Minimum = 0;
            _progress.Maximum = 100;
            root.Controls.Add(_progress);
            y += 18;

            _lblStatus = new Label();
            _lblStatus.Text = "Готово к установке.";
            _lblStatus.ForeColor = MutedColor;
            _lblStatus.Location = new Point(16, y);
            _lblStatus.Size = new Size(w, 20);
            root.Controls.Add(_lblStatus);
            y += 22;

            _txtLog = new TextBox();
            _txtLog.Multiline = true;
            _txtLog.ReadOnly = true;
            _txtLog.ScrollBars = ScrollBars.Vertical;
            _txtLog.BackColor = InputColor;
            _txtLog.ForeColor = MutedColor;
            _txtLog.BorderStyle = BorderStyle.FixedSingle;
            _txtLog.Font = new Font("Consolas", 8.5f);
            _txtLog.Location = new Point(16, y);
            _txtLog.Size = new Size(w, 92);
            root.Controls.Add(_txtLog);
            y += 100;

            // Done actions panel
            _pnlDone = CreateCard(16, y, w, 72, root);
            _pnlDone.Visible = false;

            _lblLanInfo = new Label();
            _lblLanInfo.Location = new Point(12, 8);
            _lblLanInfo.Size = new Size(644, 20);
            _lblLanInfo.ForeColor = AccentColor;
            _lblLanInfo.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
            _pnlDone.Controls.Add(_lblLanInfo);

            _btnOpenNavidrome = CreateSecondaryButton("1. Открыть Navidrome (создать админа)", 12, 34, 245, 28);
            _btnOpenNavidrome.Click += delegate { Process.Start(new ProcessStartInfo("http://localhost:4533") { UseShellExecute = true }); };
            _pnlDone.Controls.Add(_btnOpenNavidrome);

            _btnLaunchApp = CreateSecondaryButton("2. Запустить HomeMusic", 265, 34, 175, 28);
            _btnLaunchApp.Click += delegate { LaunchDesktopApp(); };
            _pnlDone.Controls.Add(_btnLaunchApp);

            _btnCopyCreds = CreateSecondaryButton("Скопировать логин и пароль", 448, 34, 206, 28);
            _btnCopyCreds.Click += delegate { CopySavedSummary(); };
            _pnlDone.Controls.Add(_btnCopyCreds);
        }

        private Panel CreateCard(int x, int y, int w, int h, Control parent)
        {
            Panel p = new Panel();
            p.Location = new Point(x, y);
            p.Size = new Size(w, h);
            p.BackColor = CardColor;
            p.Paint += delegate(object s, PaintEventArgs ev)
            {
                using (Pen pen = new Pen(BorderColor))
                {
                    ev.Graphics.DrawRectangle(pen, 0, 0, p.Width - 1, p.Height - 1);
                }
            };
            parent.Controls.Add(p);
            return p;
        }

        private void AddCardTitle(Control parent, string text, int x, int y)
        {
            Label l = new Label();
            l.Text = text;
            l.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            l.ForeColor = TextColor;
            l.Location = new Point(x, y);
            l.Size = new Size(640, 20);
            parent.Controls.Add(l);
        }

        private void AddFieldLabel(Control parent, string text, int x, int y, int w)
        {
            Label l = new Label();
            l.Text = text;
            l.ForeColor = MutedColor;
            l.Location = new Point(x, y);
            l.Size = new Size(w, 20);
            parent.Controls.Add(l);
        }

        private Label CreateBadgeLabel(Control parent, string text, int x, int y, int w)
        {
            Label l = new Label();
            l.Text = text;
            l.ForeColor = MutedColor;
            l.Location = new Point(x, y);
            l.Size = new Size(w, 20);
            parent.Controls.Add(l);
            return l;
        }

        private TextBox CreateTextBox(int x, int y, int w, string text)
        {
            TextBox tb = new TextBox();
            tb.Location = new Point(x, y);
            tb.Size = new Size(w, 23);
            tb.BackColor = InputColor;
            tb.ForeColor = TextColor;
            tb.BorderStyle = BorderStyle.FixedSingle;
            tb.Text = text;
            return tb;
        }

        private CheckBox CreateCheckBox(string text, int x, int y, int w, bool isChecked)
        {
            CheckBox cb = new CheckBox();
            cb.Text = text;
            cb.Location = new Point(x, y);
            cb.Size = new Size(w, 22);
            cb.ForeColor = TextColor;
            cb.Checked = isChecked;
            return cb;
        }

        private Button CreateSecondaryButton(string text, int x, int y, int w, int h)
        {
            Button b = new Button();
            b.Text = text;
            b.Location = new Point(x, y);
            b.Size = new Size(w, h);
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderColor = BorderColor;
            b.BackColor = InputColor;
            b.ForeColor = TextColor;
            b.Cursor = Cursors.Hand;
            return b;
        }

        private LinkLabel CreateLinkLabel(string text, int x, int y, int w)
        {
            LinkLabel ll = new LinkLabel();
            ll.Text = text;
            ll.Location = new Point(x, y);
            ll.Size = new Size(w, 18);
            ll.LinkColor = AccentColor;
            ll.ActiveLinkColor = Color.White;
            ll.TextAlign = ContentAlignment.TopRight;
            return ll;
        }

        private void BrowseFolder(TextBox target, string desc)
        {
            using (FolderBrowserDialog fbd = new FolderBrowserDialog())
            {
                fbd.Description = desc;
                if (Directory.Exists(target.Text)) fbd.SelectedPath = target.Text;
                if (fbd.ShowDialog(this) == DialogResult.OK)
                {
                    target.Text = fbd.SelectedPath;
                }
            }
        }

        private void ShowGmailHelp()
        {
            DialogResult res = MessageBox.Show(
                "Как настроить вход по почте через Gmail (1 минута):\n\n" +
                "1. Включите двухэтапную проверку в аккаунте Google.\n" +
                "2. Откройте страницу «Пароли приложений» (нажмите ОК, чтобы открыть).\n" +
                "3. Создайте пароль (например, с названием HomeMusic) и вставьте 16 букв в поле «Пароль прилож.».\n\n" +
                "Открыть страницу Google App Passwords в браузере?",
                "Настройка Gmail SMTP",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Information);
            if (res == DialogResult.Yes)
            {
                Process.Start(new ProcessStartInfo(AppPasswordsUrl) { UseShellExecute = true });
            }
        }

        private void ShowDiscordHelp()
        {
            DialogResult res = MessageBox.Show(
                "Как получить Discord Application ID (1 минута):\n\n" +
                "1. Откройте Discord Developer Portal и войдите в аккаунт.\n" +
                "2. Нажмите New Application и введите имя: HomeMusic\n" +
                "3. На вкладке General Information нажмите Copy под Application ID.\n" +
                "4. Вставьте это число в поле «Discord App ID».\n\n" +
                "Открыть Discord Developer Portal сейчас?",
                "Настройка Discord Rich Presence",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Information);
            if (res == DialogResult.Yes)
            {
                Process.Start(new ProcessStartInfo(DiscordPortalUrl) { UseShellExecute = true });
            }
        }

        private void SetBusy(bool busy)
        {
            _busy = busy;
            _btnInstall.Enabled = !busy;
            _btnRefreshEnv.Enabled = !busy;
            _btnFixPrereqs.Enabled = !busy && (!_hasWsl || string.IsNullOrEmpty(_resolvedGitExe) || string.IsNullOrEmpty(_resolvedDockerExe) || !_hasWebView2);
        }

        private void AppendLog(string line)
        {
            if (IsDisposed) return;
            if (InvokeRequired)
            {
                BeginInvoke((Action<string>)AppendLog, line);
                return;
            }
            if (!string.IsNullOrEmpty(line))
            {
                _txtLog.AppendText(line + Environment.NewLine);
            }
        }

        private void SetStatus(string text, int pct)
        {
            if (IsDisposed) return;
            if (InvokeRequired)
            {
                BeginInvoke((Action<string, int>)SetStatus, text, pct);
                return;
            }
            _lblStatus.Text = text;
            if (pct >= 0 && pct <= 100) _progress.Value = pct;
        }

        private async void RefreshEnvironmentAsync()
        {
            SetStatus("Проверяю систему...", 0);
            await Task.Run(delegate { ProbeEnvironment(); });
            UpdateEnvUi();
            SetStatus("Готово к установке.", 0);
        }

        private void ProbeEnvironment()
        {
            _hasWsl = false;
            try
            {
                string outWsl;
                int rc = RunProcessCapture("wsl.exe", "--status", 4000, out outWsl);
                if (rc == 0) _hasWsl = true;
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
                _dockerRunning = RunProcessCapture(_resolvedDockerExe, "info", 5000, out dummy) == 0;
            }

            _hasWebView2 = CheckWebView2Installed();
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
                    using (RegistryKey k = Registry.LocalMachine.OpenSubKey(p))
                    {
                        if (k != null && !string.IsNullOrEmpty(k.GetValue("pv") as string)) return true;
                    }
                    using (RegistryKey k = Registry.CurrentUser.OpenSubKey(p))
                    {
                        if (k != null && !string.IsNullOrEmpty(k.GetValue("pv") as string)) return true;
                    }
                }
                catch
                {
                }
            }
            return false;
        }

        private void UpdateEnvUi()
        {
            if (IsDisposed) return;
            _lblWsl.Text = _hasWsl ? "WSL2: установлен" : "WSL2: отсутствует";
            _lblWsl.ForeColor = _hasWsl ? AccentColor : WarnColor;

            _lblGit.Text = !string.IsNullOrEmpty(_resolvedGitExe) ? "Git: найден" : "Git: не найден";
            _lblGit.ForeColor = !string.IsNullOrEmpty(_resolvedGitExe) ? AccentColor : WarnColor;

            if (_dockerRunning)
            {
                _lblDocker.Text = "Docker: запущен";
                _lblDocker.ForeColor = AccentColor;
            }
            else if (!string.IsNullOrEmpty(_resolvedDockerExe))
            {
                _lblDocker.Text = "Docker: установлен (выкл)";
                _lblDocker.ForeColor = AccentColor;
            }
            else
            {
                _lblDocker.Text = "Docker: не установлен";
                _lblDocker.ForeColor = WarnColor;
            }

            _lblWebView2.Text = _hasWebView2 ? "WebView2: готов" : "WebView2: отсутствует";
            _lblWebView2.ForeColor = _hasWebView2 ? AccentColor : WarnColor;

            bool needPrereqs = !_hasWsl || string.IsNullOrEmpty(_resolvedGitExe) || string.IsNullOrEmpty(_resolvedDockerExe) || !_hasWebView2;
            _btnFixPrereqs.Enabled = !_busy && needPrereqs;
        }

        private async void InstallPrerequisitesAsync()
        {
            SetBusy(true);
            _txtLog.Clear();
            SetStatus("Устанавливаю недостающие компоненты...", 10);

            try
            {
                string targetRoot = Path.GetPathRoot(_txtServerDir.Text.Trim());
                if (string.IsNullOrEmpty(targetRoot)) targetRoot = @"C:\";
                bool nonC = !targetRoot.StartsWith("C:", StringComparison.OrdinalIgnoreCase);

                StringBuilder ps = new StringBuilder();
                ps.AppendLine("$ErrorActionPreference = 'Continue'");
                if (!_hasWsl)
                {
                    ps.AppendLine("Write-Host '--- Установка WSL2 ---'");
                    ps.AppendLine("wsl --install --no-distribution");
                }
                if (string.IsNullOrEmpty(_resolvedGitExe))
                {
                    ps.AppendLine("Write-Host '--- Установка Git ---'");
                    if (nonC) ps.AppendLine("winget install --id Git.Git --exact --accept-source-agreements --accept-package-agreements --location \"" + Path.Combine(targetRoot, "Git") + "\"");
                    else ps.AppendLine("winget install --id Git.Git --exact --accept-source-agreements --accept-package-agreements");
                }
                if (!_hasWebView2)
                {
                    ps.AppendLine("Write-Host '--- Установка Edge WebView2 Runtime ---'");
                    ps.AppendLine("winget install --id Microsoft.EdgeWebView2Runtime --exact --accept-source-agreements --accept-package-agreements");
                }
                if (string.IsNullOrEmpty(_resolvedDockerExe))
                {
                    ps.AppendLine("Write-Host '--- Установка Docker Desktop ---'");
                    if (nonC)
                    {
                        string instPath = Path.Combine(Path.GetTempPath(), "DockerDesktopInstaller.exe");
                        ps.AppendLine("Write-Host 'Скачиваю официальный Docker Desktop Installer...'");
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
                ps.AppendLine("Write-Host 'Готово. Если Windows попросила перезагрузку для WSL2 — перезагрузите ПК и снова запустите установщик.'");
                ps.AppendLine("Read-Host 'Нажмите Enter, чтобы закрыть окно'");

                string tempPs = Path.Combine(Path.GetTempPath(), "hm_prereqs_" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".ps1");
                File.WriteAllText(tempPs, ps.ToString(), new UTF8Encoding(true));

                AppendLog("Запуск установки недостающих компонентов от имени администратора...");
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

                UpdateEnvUi();
                SetStatus("Проверка компонентов завершена.", 100);
            }
            catch (Exception ex)
            {
                AppendLog("Ошибка установки компонентов: " + ex.Message);
                SetStatus("Установка компонентов отменена или завершилась с ошибкой.", 0);
            }
            finally
            {
                SetBusy(false);
            }
        }

        private async void StartInstallAsync()
        {
            string serverDir = _txtServerDir.Text.Trim();
            string musicDir = _txtMusicDir.Text.Trim();
            string adminUser = _txtAdminUser.Text.Trim();
            string adminPass = _txtAdminPass.Text;
            bool useSmtp = _chkSmtp.Checked;
            string smtpUser = useSmtp ? _txtSmtpUser.Text.Trim() : "";
            string smtpPass = useSmtp ? (_txtSmtpPass.Text ?? "").Replace(" ", "").Trim() : "";
            bool useDiscord = _chkDiscord.Checked;
            string discordId = useDiscord ? _txtDiscordId.Text.Trim() : "";
            bool createShortcut = _chkShortcut.Checked;
            bool openFirewall = _chkFirewall.Checked;

            if (string.IsNullOrEmpty(serverDir) || string.IsNullOrEmpty(musicDir))
            {
                MessageBox.Show("Укажите папку сервера и папку музыки.", "HomeMusic", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (string.IsNullOrEmpty(adminUser) || string.IsNullOrEmpty(adminPass))
            {
                MessageBox.Show("Укажите логин и пароль администратора.", "HomeMusic", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (useSmtp && (string.IsNullOrEmpty(smtpUser) || string.IsNullOrEmpty(smtpPass)))
            {
                MessageBox.Show("Заполните Gmail и пароль приложения или снимите галочку входа по почте.", "HomeMusic", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (useDiscord && string.IsNullOrEmpty(discordId))
            {
                MessageBox.Show("Вставьте Discord Application ID или снимите галочку интеграции Discord.", "HomeMusic", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            SetBusy(true);
            _pnlDone.Visible = false;
            _txtLog.Clear();

            try
            {
                await Task.Run(delegate
                {
                    ProbeEnvironment();
                });
                UpdateEnvUi();

                if (string.IsNullOrEmpty(_resolvedGitExe) || string.IsNullOrEmpty(_resolvedDockerExe) || !_hasWsl)
                {
                    MessageBox.Show(
                        "Не найдены обязательные компоненты (WSL2 / Git / Docker Desktop).\n" +
                        "Нажмите кнопку «Доустановить недостающие компоненты» выше и затем повторите установку.",
                        "Необходимы компоненты", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    SetStatus("Установите недостающие компоненты (WSL2 / Git / Docker).", 0);
                    return;
                }

                // 1. Ensure Docker Desktop is running
                if (!_dockerRunning && !string.IsNullOrEmpty(_resolvedDockerDesktop))
                {
                    SetStatus("1/5 Запускаю Docker Desktop...", 15);
                    AppendLog("Docker Desktop не запущен — запускаю " + _resolvedDockerDesktop + "...");
                    Process.Start(new ProcessStartInfo(_resolvedDockerDesktop) { UseShellExecute = true });

                    bool started = false;
                    for (int i = 0; i < 90; i++)
                    {
                        Thread.Sleep(2000);
                        string dummy;
                        if (RunProcessCapture(_resolvedDockerExe, "info", 4000, out dummy) == 0)
                        {
                            started = true;
                            break;
                        }
                    }
                    if (!started)
                    {
                        throw new Exception("Docker Desktop не запустился за 3 минуты. Откройте его вручную и повторите.");
                    }
                    _dockerRunning = true;
                    UpdateEnvUi();
                }

                // 2. Locate or download release payload
                SetStatus("2/5 Подготовка файлов приложения...", 30);
                string payloadDir = await Task.Run(delegate { return EnsurePayloadDirectory(); });
                AppendLog("Пакет файлов: " + payloadDir);

                // 3. Open firewall if requested (elevated once)
                if (openFirewall)
                {
                    SetStatus("3/5 Настройка правил брандмауэра...", 42);
                    AppendLog("Открываю порты 4533 и 8080 в брандмауэре Windows (Private)...");
                    try
                    {
                        string fwCmd = "-NoProfile -Command \"New-NetFirewallRule -DisplayName 'HomeMusic Navidrome (4533)' -Direction Inbound -Protocol TCP -LocalPort 4533 -Action Allow -Profile Private -ErrorAction SilentlyContinue | Out-Null; New-NetFirewallRule -DisplayName 'HomeMusic Hub (8080)' -Direction Inbound -Protocol TCP -LocalPort 8080 -Action Allow -Profile Private -ErrorAction SilentlyContinue | Out-Null\"";
                        ProcessStartInfo fwPsi = new ProcessStartInfo("powershell.exe", fwCmd);
                        fwPsi.Verb = "runas";
                        fwPsi.UseShellExecute = true;
                        fwPsi.WindowStyle = ProcessWindowStyle.Hidden;
                        using (Process p = Process.Start(fwPsi))
                        {
                            if (p != null) p.WaitForExit();
                        }
                    }
                    catch (Exception fwEx)
                    {
                        AppendLog("Предупреждение брандмауэра: " + fwEx.Message);
                    }
                }

                // 4. Run server installer script
                SetStatus("3/5 Разворачивание сервера HomeMusic (Docker, первый запуск ~2-4 мин)...", 55);
                await Task.Run(delegate
                {
                    string installPs = Path.Combine(payloadDir, @"scripts\install-server.ps1");
                    if (!File.Exists(installPs)) installPs = Path.Combine(payloadDir, "install-server.ps1");

                    bool envExisted = File.Exists(Path.Combine(serverDir, ".env"));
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
                    script.AppendLine(" }");
                    script.AppendLine("& " + PsQuote(installPs) + " @p");
                    script.AppendLine("if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }");

                    string runner = Path.Combine(Path.GetTempPath(), "hm_run_" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".ps1");
                    File.WriteAllText(runner, script.ToString(), new UTF8Encoding(true));
                    try
                    {
                        int exitCode = RunProcessStreaming("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -File \"" + runner + "\"");
                        if (exitCode != 0) throw new Exception("Скрипт установки сервера завершился с кодом " + exitCode);
                    }
                    finally
                    {
                        try { File.Delete(runner); } catch { }
                    }
                });

                // 5. Install desktop-app, generate icon, write config, create shortcut
                SetStatus("4/5 Установка настольного приложения HomeMusic.exe...", 85);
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
                        if (!File.Exists(src)) src = Path.Combine(payloadDir, @"desktop-app\" + name);
                        if (!File.Exists(src)) throw new Exception("Не найден файл в пакете релиза: " + name);
                        File.Copy(src, Path.Combine(desktopAppDir, name), true);
                    }

                    string srcCs = Path.Combine(payloadDir, @"src\HomeMusicApp.cs");
                    if (File.Exists(srcCs))
                    {
                        File.Copy(srcCs, Path.Combine(desktopAppDir, "HomeMusicApp.cs"), true);
                    }

                    // Copy icon from archive/repo or generate homemusic.ico from PNG
                    string icoDst = Path.Combine(desktopAppDir, "homemusic.ico");
                    string icoRootDst = Path.Combine(serverDir, "homemusic.ico");
                    string payloadIco = Path.Combine(payloadDir, "homemusic.ico");
                    if (!File.Exists(payloadIco)) payloadIco = Path.Combine(payloadDir, @"assets\homemusic.ico");
                    string payloadPng = Path.Combine(payloadDir, @"assets\homemusic.png");
                    if (!File.Exists(payloadPng)) payloadPng = Path.Combine(payloadDir, "homemusic.png");
                    string iconPng = File.Exists(payloadPng) ? payloadPng : Path.Combine(serverDir, @"web\public\icons\icon-512.png");
                    if (File.Exists(payloadIco))
                    {
                        File.Copy(payloadIco, icoDst, true);
                        File.Copy(icoDst, icoRootDst, true);
                        AppendLog("Иконка скопирована: " + icoDst);
                    }
                    else if (File.Exists(iconPng))
                    {
                        CreateIcoFromPng(iconPng, icoDst);
                        File.Copy(icoDst, icoRootDst, true);
                        AppendLog("Создана иконка приложения: " + icoDst);
                    }

                    // Recompile HomeMusic.exe locally if .NET csc.exe is present so .exe itself embeds the icon
                    string csc = @"C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe";
                    string localCs = Path.Combine(desktopAppDir, "HomeMusicApp.cs");
                    if (File.Exists(csc) && File.Exists(localCs) && File.Exists(icoDst))
                    {
                        string compileOut;
                        string compileArgs = "/nologo /target:winexe /platform:x64 /optimize+ /utf8output "
                            + "/win32icon:\"" + icoDst + "\" "
                            + "/out:\"" + Path.Combine(desktopAppDir, "HomeMusic.exe") + "\" "
                            + "/r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll "
                            + "/r:\"" + Path.Combine(desktopAppDir, "Microsoft.Web.WebView2.Core.dll") + "\" "
                            + "/r:\"" + Path.Combine(desktopAppDir, "Microsoft.Web.WebView2.WinForms.dll") + "\" "
                            + "\"" + localCs + "\"";
                        if (RunProcessCapture(csc, compileArgs, 15000, out compileOut) == 0)
                        {
                            AppendLog("Встроена иконка в HomeMusic.exe.");
                        }
                    }

                    // Write homemusic.json preserving window / existing unrelated entries if needed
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
                    AppendLog("Конфигурация сохранена: " + Path.Combine(desktopAppDir, "homemusic.json"));

                    if (createShortcut)
                    {
                        string lnkPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "HomeMusic.lnk");
                        CreateShortcut(lnkPath, Path.Combine(desktopAppDir, "HomeMusic.exe"), desktopAppDir, File.Exists(icoDst) ? icoDst : "");
                        AppendLog("Ярлык создан: " + lnkPath);
                    }
                });

                SetStatus("5/5 Готово! Сервер и настольное приложение установлены.", 100);
                string lanIp = GetLocalLanIp();
                _lblLanInfo.Text = !string.IsNullOrEmpty(lanIp)
                    ? string.Format("Готово! Для Android в домашней сети: http://{0}:4533 и http://{0}:8080", lanIp)
                    : "Готово! Нажмите 1, чтобы создать админа в Navidrome, затем 2 — для запуска HomeMusic.";
                _pnlDone.Visible = true;
            }
            catch (Exception ex)
            {
                AppendLog("ОШИБКА: " + ex.Message);
                SetStatus("Установка завершилась с ошибкой.", 0);
                MessageBox.Show("Установка не завершена:\n" + ex.Message, "HomeMusic Setup", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                SetBusy(false);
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
                @"HomeMusicSetup\payload\v0.1");
            if (HasLocalPayload(cacheRoot)) return cacheRoot;

            AppendLog("Скачиваю файлы релиза v0.1 с GitHub...");
            string tmpZip = Path.Combine(Path.GetTempPath(), "HomeMusic-Desktop-v0.1.zip");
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
            bool hasExe = File.Exists(Path.Combine(dir, "HomeMusic.exe")) || File.Exists(Path.Combine(dir, @"desktop-app\HomeMusic.exe"));
            bool hasScript = File.Exists(Path.Combine(dir, @"scripts\install-server.ps1")) || File.Exists(Path.Combine(dir, "install-server.ps1"));
            return hasExe && hasScript;
        }

        private static void StopRunningDesktopApp()
        {
            bool killed = false;
            foreach (Process p in Process.GetProcessesByName("HomeMusic"))
            {
                try
                {
                    p.Kill();
                    p.WaitForExit(1500);
                    killed = true;
                }
                catch
                {
                }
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

        private void CopySavedSummary()
        {
            string lan = GetLocalLanIp();
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("HomeMusic Admin Login: " + _txtAdminUser.Text.Trim());
            sb.AppendLine("HomeMusic Admin Password: " + _txtAdminPass.Text);
            sb.AppendLine("Navidrome: http://localhost:4533");
            sb.AppendLine("Hub: http://localhost:8080");
            if (!string.IsNullOrEmpty(lan))
            {
                sb.AppendLine(string.Format("LAN (Android): http://{0}:4533 | http://{0}:8080", lan));
            }
            Clipboard.SetText(sb.ToString());
            SetStatus("Логин, пароль и адреса скопированы в буфер обмена.", 100);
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
                p.OutputDataReceived += delegate(object s, DataReceivedEventArgs ev)
                {
                    if (ev.Data != null) AppendLog(ev.Data);
                };
                p.ErrorDataReceived += delegate(object s, DataReceivedEventArgs ev)
                {
                    if (ev.Data != null) AppendLog(ev.Data);
                };
                p.Start();
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                p.WaitForExit();
                return p.ExitCode;
            }
        }

        private static int RunProcessCapture(string exe, string args, int timeoutMs, out string output)
        {
            output = "";
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = exe;
                psi.Arguments = args;
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                using (Process p = Process.Start(psi))
                {
                    output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
                    if (!p.WaitForExit(timeoutMs))
                    {
                        try { p.Kill(); } catch { }
                        return -1;
                    }
                    return p.ExitCode;
                }
            }
            catch
            {
                return -1;
            }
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
                catch
                {
                }
            }
            return FirstExisting(candidates);
        }

        private static string FirstExisting(string[] candidates)
        {
            foreach (string c in candidates)
            {
                if (!string.IsNullOrEmpty(c) && File.Exists(c)) return c;
            }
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
            using (RandomNumberGenerator rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(buf);
            }
            char[] result = new char[length];
            for (int i = 0; i < length; i++)
            {
                result[i] = chars[buf[i] % chars.Length];
            }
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
            catch
            {
            }
            return "";
        }

        private static void CreateShortcut(string lnkPath, string targetPath, string workDir, string icoPath)
        {
            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            object shell = Activator.CreateInstance(shellType);
            object sc = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnkPath });
            Type scType = sc.GetType();
            scType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, sc, new object[] { targetPath });
            scType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, sc, new object[] { workDir });
            scType.InvokeMember("Description", BindingFlags.SetProperty, null, sc, new object[] { "HomeMusic — настольное приложение" });
            if (!string.IsNullOrEmpty(icoPath) && File.Exists(icoPath))
            {
                scType.InvokeMember("IconLocation", BindingFlags.SetProperty, null, sc, new object[] { icoPath + ",0" });
            }
            scType.InvokeMember("Save", BindingFlags.InvokeMethod, null, sc, null);
        }

        private static void CreateIcoFromPng(string pngPath, string icoPath)
        {
            int[] sizes = new int[] { 16, 32, 48, 256 };
            List<byte[]> frames = new List<byte[]>();

            using (Image src = Image.FromFile(pngPath))
            {
                foreach (int sz in sizes)
                {
                    using (Bitmap bmp = new Bitmap(sz, sz, PixelFormat.Format32bppArgb))
                    using (Graphics g = Graphics.FromImage(bmp))
                    using (MemoryStream ms = new MemoryStream())
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.SmoothingMode = SmoothingMode.HighQuality;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        g.DrawImage(src, 0, 0, sz, sz);
                        bmp.Save(ms, ImageFormat.Png);
                        frames.Add(ms.ToArray());
                    }
                }
            }

            using (FileStream fs = new FileStream(icoPath, FileMode.Create, FileAccess.Write))
            using (BinaryWriter bw = new BinaryWriter(fs))
            {
                bw.Write((ushort)0);
                bw.Write((ushort)1);
                bw.Write((ushort)sizes.Length);

                int offset = 6 + 16 * sizes.Length;
                for (int i = 0; i < sizes.Length; i++)
                {
                    byte dim = sizes[i] >= 256 ? (byte)0 : (byte)sizes[i];
                    bw.Write(dim);
                    bw.Write(dim);
                    bw.Write((byte)0);
                    bw.Write((byte)0);
                    bw.Write((ushort)1);
                    bw.Write((ushort)32);
                    bw.Write((uint)frames[i].Length);
                    bw.Write((uint)offset);
                    offset += frames[i].Length;
                }

                foreach (byte[] data in frames)
                {
                    bw.Write(data);
                }
            }
        }
    }
}
