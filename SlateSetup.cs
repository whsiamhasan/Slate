using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace SlateSetup
{
    internal sealed class SetupForm : Form
    {
        private readonly TextBox _pathBox;
        private readonly CheckBox _chkDesktop;
        private readonly CheckBox _chkStartMenu;
        private readonly CheckBox _chkLaunch;
        private readonly Button _btnInstall;
        private readonly Button _btnBrowse;
        private readonly Label _statusLabel;
        private readonly ProgressBar _progress;

        private int S(int px, float scale) { return (int)Math.Round(px * scale); }

        public SetupForm()
        {
            float scale;
            using (var g = CreateGraphics()) { scale = Math.Max(1.0f, g.DpiX / 96f); }

            Text = "Slate Setup";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.White;
            ForeColor = Color.FromArgb(29, 29, 31);
            Font = new Font("Segoe UI", 9.5f);
            AutoScaleMode = AutoScaleMode.None;
            ClientSize = new Size(S(540, scale), S(380, scale));
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 6,
                Padding = new Padding(S(28, scale), S(24, scale), S(28, scale), S(24, scale)),
                BackColor = Color.White
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // 0: Header
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // 1: Divider
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // 2: Install location
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // 3: Checkboxes
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f)); // 4: Spacer + Progress
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // 5: Footer

            // 0: Header
            var header = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                ColumnCount = 2,
                RowCount = 2,
                Margin = new Padding(0, 0, 0, S(16, scale))
            };
            header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            header.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            header.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var pic = new PictureBox
            {
                Width = S(48, scale),
                Height = S(48, scale),
                SizeMode = PictureBoxSizeMode.Zoom,
                Margin = new Padding(0, 0, S(14, scale), 0)
            };
            try
            {
                using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("icon.png"))
                {
                    if (s != null) pic.Image = Image.FromStream(s);
                }
            }
            catch { }
            header.Controls.Add(pic, 0, 0);
            header.SetRowSpan(pic, 2);

            var title = new Label
            {
                Text = "Install Slate",
                AutoSize = true,
                Font = new Font("Segoe UI", 15f, FontStyle.Bold),
                ForeColor = Color.FromArgb(29, 29, 31),
                Margin = new Padding(0, 0, 0, S(2, scale))
            };
            header.Controls.Add(title, 1, 0);

            var subtitle = new Label
            {
                Text = "Minimal Windows Disk Space Analyzer · v1.0.0",
                AutoSize = true,
                ForeColor = Color.FromArgb(110, 110, 115),
                Margin = new Padding(0)
            };
            header.Controls.Add(subtitle, 1, 1);
            root.Controls.Add(header, 0, 0);

            // 1: Divider
            var divider = new Panel
            {
                Dock = DockStyle.Top,
                Height = Math.Max(1, S(1, scale)),
                BackColor = Color.FromArgb(229, 229, 234),
                Margin = new Padding(0, 0, 0, S(16, scale))
            };
            root.Controls.Add(divider, 0, 1);

            // 2: Install location
            var locPanel = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                ColumnCount = 2,
                RowCount = 2,
                Margin = new Padding(0, 0, 0, S(16, scale))
            };
            locPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            locPanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            locPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            locPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var dirLabel = new Label
            {
                Text = "Install location",
                AutoSize = true,
                ForeColor = Color.FromArgb(110, 110, 115),
                Margin = new Padding(0, 0, 0, S(6, scale))
            };
            locPanel.Controls.Add(dirLabel, 0, 0);
            locPanel.SetColumnSpan(dirLabel, 2);

            string defaultDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Slate");
            _pathBox = new TextBox
            {
                Text = defaultDir,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, S(2, scale), S(10, scale), 0)
            };
            locPanel.Controls.Add(_pathBox, 0, 1);

            _btnBrowse = new Button
            {
                Text = "Browse…",
                AutoSize = true,
                MinimumSize = new Size(S(96, scale), S(32, scale)),
                Padding = new Padding(S(10, scale), S(4, scale), S(10, scale), S(4, scale)),
                BackColor = Color.FromArgb(245, 245, 247),
                ForeColor = Color.FromArgb(29, 29, 31),
                FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand,
                Margin = new Padding(0)
            };
            _btnBrowse.FlatAppearance.BorderColor = Color.FromArgb(209, 209, 214);
            _btnBrowse.FlatAppearance.BorderSize = 1;
            _btnBrowse.Click += (s, e) =>
            {
                using (var dlg = new FolderBrowserDialog { SelectedPath = _pathBox.Text })
                {
                    if (dlg.ShowDialog() == DialogResult.OK)
                    {
                        string sel = dlg.SelectedPath;
                        if (!sel.EndsWith("\\Slate", StringComparison.OrdinalIgnoreCase))
                            sel = Path.Combine(sel, "Slate");
                        _pathBox.Text = sel;
                    }
                }
            };
            locPanel.Controls.Add(_btnBrowse, 1, 1);
            root.Controls.Add(locPanel, 0, 2);

            // 3: Checkboxes
            var opts = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                Margin = new Padding(0, 0, 0, S(12, scale))
            };
            _chkDesktop = new CheckBox { Text = "Create Desktop shortcut", AutoSize = true, Checked = true, Margin = new Padding(0, 0, 0, S(8, scale)) };
            _chkStartMenu = new CheckBox { Text = "Create Start Menu shortcut", AutoSize = true, Checked = true, Margin = new Padding(0, 0, 0, S(8, scale)) };
            _chkLaunch = new CheckBox { Text = "Launch Slate after installation", AutoSize = true, Checked = true, Margin = new Padding(0) };
            opts.Controls.Add(_chkDesktop);
            opts.Controls.Add(_chkStartMenu);
            opts.Controls.Add(_chkLaunch);
            root.Controls.Add(opts, 0, 3);

            // 4: Progress
            var progWrap = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, S(6, scale), 0, S(6, scale)) };
            _progress = new ProgressBar { Dock = DockStyle.Bottom, Height = S(8, scale), Visible = false };
            progWrap.Controls.Add(_progress);
            root.Controls.Add(progWrap, 0, 4);

            // 5: Footer
            var footer = new TableLayoutPanel
            {
                Dock = DockStyle.Bottom,
                AutoSize = true,
                ColumnCount = 2,
                RowCount = 1,
                Margin = new Padding(0, S(8, scale), 0, 0)
            };
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            footer.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            _statusLabel = new Label
            {
                Text = "Ready to install.",
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                ForeColor = Color.FromArgb(110, 110, 115),
                Margin = new Padding(0)
            };
            footer.Controls.Add(_statusLabel, 0, 0);

            _btnInstall = new Button
            {
                Text = "Install",
                AutoSize = true,
                MinimumSize = new Size(S(116, scale), S(36, scale)),
                Padding = new Padding(S(16, scale), S(6, scale), S(16, scale), S(6, scale)),
                BackColor = Color.FromArgb(29, 29, 31),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand,
                Margin = new Padding(0)
            };
            _btnInstall.FlatAppearance.BorderSize = 0;
            _btnInstall.Click += (s, e) => DoInstall();
            footer.Controls.Add(_btnInstall, 1, 0);
            root.Controls.Add(footer, 0, 5);

            Controls.Add(root);
            AcceptButton = _btnInstall;
        }

        private void DoInstall()
        {
            _btnInstall.Enabled = false;
            _btnBrowse.Enabled = false;
            _progress.Visible = true;
            _progress.Value = 25;
            _statusLabel.Text = "Installing Slate…";
            Application.DoEvents();

            try
            {
                string installDir = _pathBox.Text.Trim();
                InstallerEngine.Install(installDir, _chkDesktop.Checked, _chkStartMenu.Checked);
                _progress.Value = 100;
                _statusLabel.Text = "Installed.";

                string exePath = Path.Combine(installDir, "Slate.exe");
                if (_chkLaunch.Checked && File.Exists(exePath))
                {
                    Process.Start(new ProcessStartInfo(exePath) { WorkingDirectory = installDir, UseShellExecute = true });
                }
                else
                {
                    MessageBox.Show("Slate has been installed to:\n" + installDir, "Slate Setup", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                Close();
            }
            catch (Exception ex)
            {
                _btnInstall.Enabled = true;
                _btnBrowse.Enabled = true;
                _progress.Visible = false;
                _statusLabel.Text = "Installation failed.";
                MessageBox.Show("Installation error:\n\n" + ex.Message, "Slate Setup", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }

    internal static class InstallerEngine
    {
        private const string UninstallRegKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Slate";

        public static void Install(string installDir, bool desktopShortcut, bool startMenuShortcut)
        {
            Directory.CreateDirectory(installDir);
            var asm = Assembly.GetExecutingAssembly();

            ExtractResource(asm, "payload/Slate.exe", Path.Combine(installDir, "Slate.exe"));
            ExtractResource(asm, "payload/Microsoft.Web.WebView2.Core.dll", Path.Combine(installDir, "Microsoft.Web.WebView2.Core.dll"));
            ExtractResource(asm, "payload/Microsoft.Web.WebView2.WinForms.dll", Path.Combine(installDir, "Microsoft.Web.WebView2.WinForms.dll"));
            ExtractResource(asm, "payload/WebView2Loader.dll", Path.Combine(installDir, "WebView2Loader.dll"));

            // Copy setup itself as uninstaller helper
            string uninstallerExe = Path.Combine(installDir, "Slate-Uninstaller.exe");
            File.Copy(Application.ExecutablePath, uninstallerExe, true);

            string exePath = Path.Combine(installDir, "Slate.exe");
            if (desktopShortcut)
            {
                string desk = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
                CreateShortcut(Path.Combine(desk, "Slate.lnk"), exePath, installDir, "Minimal Windows Disk Space Analyzer");
            }
            if (startMenuShortcut)
            {
                string sm = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu), "Programs", "Slate");
                Directory.CreateDirectory(sm);
                CreateShortcut(Path.Combine(sm, "Slate.lnk"), exePath, installDir, "Minimal Windows Disk Space Analyzer");
            }

            using (var key = Registry.LocalMachine.CreateSubKey(UninstallRegKey))
            {
                if (key != null)
                {
                    key.SetValue("DisplayName", "Slate");
                    key.SetValue("DisplayVersion", "1.0.0");
                    key.SetValue("Publisher", "Slate");
                    key.SetValue("InstallLocation", installDir);
                    key.SetValue("DisplayIcon", exePath);
                    key.SetValue("UninstallString", "\"" + uninstallerExe + "\" --uninstall");
                    key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                    key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                }
            }
        }

        public static void Uninstall()
        {
            try
            {
                using (var key = Registry.LocalMachine.OpenSubKey(UninstallRegKey))
                {
                    string dir = key != null ? key.GetValue("InstallLocation") as string : null;
                    if (string.IsNullOrEmpty(dir))
                        dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Slate");

                    try { File.Delete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), "Slate.lnk")); } catch { }
                    try { Directory.Delete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu), "Programs", "Slate"), true); } catch { }

                    foreach (string f in new[] { "Slate.exe", "Microsoft.Web.WebView2.Core.dll", "Microsoft.Web.WebView2.WinForms.dll", "WebView2Loader.dll" })
                    {
                        try { File.Delete(Path.Combine(dir, f)); } catch { }
                    }
                }
                Registry.LocalMachine.DeleteSubKeyTree(UninstallRegKey, false);
                MessageBox.Show("Slate has been uninstalled.", "Slate", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show("Uninstall error: " + ex.Message, "Slate", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private static void ExtractResource(Assembly asm, string resName, string outPath)
        {
            using (var s = asm.GetManifestResourceStream(resName))
            {
                if (s == null) throw new Exception("Missing embedded resource: " + resName);
                using (var fs = File.Create(outPath))
                {
                    s.CopyTo(fs);
                }
            }
        }

        private static void CreateShortcut(string lnkPath, string targetPath, string workDir, string desc)
        {
            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) return;
            dynamic shell = Activator.CreateInstance(shellType);
            try
            {
                dynamic shortcut = shell.CreateShortcut(lnkPath);
                shortcut.TargetPath = targetPath;
                shortcut.WorkingDirectory = workDir;
                shortcut.Description = desc;
                shortcut.IconLocation = targetPath + ",0";
                shortcut.Save();
            }
            finally
            {
                Marshal.FinalReleaseComObject(shell);
            }
        }
    }

    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            if (args.Length > 0 && args[0] == "--uninstall")
            {
                Application.EnableVisualStyles();
                InstallerEngine.Uninstall();
                return 0;
            }
            if (args.Length > 0 && args[0] == "/S")
            {
                string dir = args.Length > 1 ? args[1] : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Slate");
                InstallerEngine.Install(dir, false, false);
                return 0;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new SetupForm());
            return 0;
        }
    }
}
