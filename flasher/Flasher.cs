using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.IO.Ports;
using System.Management;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace BeybladeXFlasher
{
    internal sealed class ComPortItem
    {
        public string Port { get; private set; }
        public string Display { get; private set; }
        public int Priority { get; private set; }

        public ComPortItem(string port, string display, int priority)
        {
            Port = port;
            Display = display;
            Priority = priority;
        }

        public override string ToString() { return Display; }
    }

    internal sealed class HexDataRef
    {
        public int LineIndex;
        public int ByteOffset;
    }

    public sealed class FlasherForm : Form
    {
        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        private readonly ComboBox _portCombo;
        private readonly Button _refreshBtn;
        private readonly TextBox _hexBox;
        private readonly Button _browseBtn;
        private readonly NumericUpDown _maxScoreNum;
        private readonly NumericUpDown _sleepMinNum;
        private readonly Button _flashBtn;
        private readonly Label _statusLabel;
        private readonly TextBox _logBox;

        private string _customHexPath;
        private bool _isFlashing;

        private static int S(int px, float scale)
        {
            return (int)Math.Round(px * scale);
        }

        public FlasherForm()
        {
            float scale = 1.0f;
            using (Graphics g = CreateGraphics())
            {
                scale = g.DpiX / 96.0f;
            }

            Text = "Beyblade X Scorer - One-Click Uploader (ATtiny412)";
            AutoScaleMode = AutoScaleMode.None;
            Font = new Font("Segoe UI", 9.5f);
            BackColor = Color.FromArgb(245, 247, 250);
            ClientSize = new Size(S(640, scale), S(560, scale));
            MinimumSize = new Size(S(560, scale), S(480, scale));
            StartPosition = FormStartPosition.CenterScreen;

            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 9,
                Padding = new Padding(S(14, scale), S(10, scale), S(14, scale), S(14, scale))
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            for (int r = 0; r < 8; r++) root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            // Row 0: Safety Warning Banner
            var warnPanel = new Panel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = Color.FromArgb(255, 243, 205),
                Padding = new Padding(S(10, scale), S(8, scale), S(10, scale), S(8, scale)),
                Margin = new Padding(0, 0, 0, S(10, scale))
            };
            var warnLabel = new Label
            {
                AutoSize = true,
                Dock = DockStyle.Fill,
                Text = "WARNING: Remove the CR2032 battery BEFORE connecting the 3.3V SerialUPDI programmer!",
                ForeColor = Color.FromArgb(133, 100, 4),
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold)
            };
            warnPanel.Controls.Add(warnLabel);
            warnPanel.SizeChanged += (s, e) =>
            {
                int w = Math.Max(100, warnPanel.ClientSize.Width - warnPanel.Padding.Horizontal);
                warnLabel.MaximumSize = new Size(w, 0);
            };
            root.Controls.Add(warnPanel, 0, 0);

            // Row 1: COM Port Label
            var portLbl = new Label
            {
                AutoSize = true,
                Text = "SerialUPDI COM Port:",
                Margin = new Padding(0, 0, 0, S(4, scale))
            };
            root.Controls.Add(portLbl, 0, 1);

            // Row 2: COM Port Combo + Refresh Button
            var portRow = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 2,
                RowCount = 1,
                Margin = new Padding(0, 0, 0, S(10, scale))
            };
            portRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            portRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            _portCombo = new ComboBox
            {
                Dock = DockStyle.Fill,
                DropDownStyle = ComboBoxStyle.DropDownList,
                Margin = new Padding(0, 0, S(8, scale), 0)
            };
            _refreshBtn = new Button
            {
                Text = "Refresh",
                AutoSize = true,
                MinimumSize = new Size(S(96, scale), S(28, scale)),
                Padding = new Padding(S(8, scale), S(2, scale), S(8, scale), S(2, scale)),
                Margin = new Padding(0),
                UseVisualStyleBackColor = true
            };
            _refreshBtn.Click += (s, e) => RefreshPorts();
            portRow.Controls.Add(_portCombo, 0, 0);
            portRow.Controls.Add(_refreshBtn, 1, 0);
            root.Controls.Add(portRow, 0, 2);

            // Row 3: Firmware Label
            var hexTitle = new Label
            {
                AutoSize = true,
                Text = "Firmware (.hex):",
                Margin = new Padding(0, 0, 0, S(4, scale))
            };
            root.Controls.Add(hexTitle, 0, 3);

            // Row 4: Firmware Path Box + Browse Button
            var hexRow = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 2,
                RowCount = 1,
                Margin = new Padding(0, 0, 0, S(10, scale))
            };
            hexRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            hexRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            _hexBox = new TextBox
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                BackColor = Color.White,
                Margin = new Padding(0, S(1, scale), S(8, scale), 0)
            };
            _browseBtn = new Button
            {
                Text = "Browse...",
                AutoSize = true,
                MinimumSize = new Size(S(96, scale), S(28, scale)),
                Padding = new Padding(S(8, scale), S(2, scale), S(8, scale), S(2, scale)),
                Margin = new Padding(0),
                UseVisualStyleBackColor = true
            };
            _browseBtn.Click += OnBrowseHex;
            hexRow.Controls.Add(_hexBox, 0, 0);
            hexRow.Controls.Add(_browseBtn, 1, 0);
            root.Controls.Add(hexRow, 0, 4);

            // Row 5: Firmware Settings GroupBox
            var cfgGroup = new GroupBox
            {
                Text = "Firmware Settings (Applied on Upload)",
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(S(10, scale), S(6, scale), S(10, scale), S(10, scale)),
                Margin = new Padding(0, 0, 0, S(12, scale))
            };

            var cfgFlow = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                WrapContents = true,
                FlowDirection = FlowDirection.LeftToRight
            };

            var maxScoreLbl = new Label
            {
                AutoSize = true,
                Text = "Max Score (1-9):",
                Margin = new Padding(0, S(6, scale), S(6, scale), S(4, scale))
            };
            _maxScoreNum = new NumericUpDown
            {
                Width = S(64, scale),
                Minimum = 1,
                Maximum = 9,
                Value = 4,
                TextAlign = HorizontalAlignment.Center,
                Margin = new Padding(0, S(2, scale), S(24, scale), S(2, scale))
            };

            var sleepLbl = new Label
            {
                AutoSize = true,
                Text = "Auto Screen-Off (1-20 min):",
                Margin = new Padding(0, S(6, scale), S(6, scale), S(4, scale))
            };
            _sleepMinNum = new NumericUpDown
            {
                Width = S(64, scale),
                Minimum = 1,
                Maximum = 20,
                Value = 5,
                TextAlign = HorizontalAlignment.Center,
                Margin = new Padding(0, S(2, scale), S(6, scale), S(2, scale))
            };
            var minUnitLbl = new Label
            {
                AutoSize = true,
                Text = "min",
                Margin = new Padding(0, S(6, scale), 0, S(4, scale))
            };

            cfgFlow.Controls.AddRange(new Control[]
            {
                maxScoreLbl, _maxScoreNum, sleepLbl, _sleepMinNum, minUnitLbl
            });
            cfgGroup.Controls.Add(cfgFlow);
            root.Controls.Add(cfgGroup, 0, 5);

            // Row 6: Primary Upload Button
            _flashBtn = new Button
            {
                Text = "Upload Firmware",
                Dock = DockStyle.Fill,
                Height = S(42, scale),
                BackColor = Color.FromArgb(37, 99, 235),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 11f, FontStyle.Bold),
                Cursor = Cursors.Hand,
                Margin = new Padding(0, 0, 0, S(8, scale))
            };
            _flashBtn.FlatAppearance.BorderSize = 0;
            _flashBtn.Click += OnFlashClick;
            root.Controls.Add(_flashBtn, 0, 6);

            // Row 7: Status Label
            _statusLabel = new Label
            {
                AutoSize = true,
                Dock = DockStyle.Fill,
                Text = "Ready. Select a COM port, adjust settings, and click Upload Firmware.",
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                ForeColor = Color.FromArgb(55, 65, 81),
                Margin = new Padding(0, 0, 0, S(8, scale))
            };
            root.SizeChanged += (s, e) =>
            {
                int w = Math.Max(100, root.ClientSize.Width - root.Padding.Horizontal);
                _statusLabel.MaximumSize = new Size(w, 0);
            };
            root.Controls.Add(_statusLabel, 0, 7);

            // Row 8: Output Log Box
            _logBox = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                BackColor = Color.FromArgb(17, 24, 39),
                ForeColor = Color.FromArgb(229, 231, 235),
                Font = new Font("Consolas", 9f),
                WordWrap = false,
                Margin = new Padding(0)
            };
            root.Controls.Add(_logBox, 0, 8);

            Controls.Add(root);

            UpdateHexDisplay();
            RefreshPorts();
        }

        private string GetAdjacentHexPath()
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string candidate = Path.Combine(baseDir, "firmware.hex");
            return File.Exists(candidate) ? candidate : null;
        }

        private void UpdateHexDisplay()
        {
            if (!string.IsNullOrEmpty(_customHexPath) && File.Exists(_customHexPath))
            {
                _hexBox.Text = Path.GetFileName(_customHexPath) + "  (Custom File)";
                return;
            }

            string adjacent = GetAdjacentHexPath();
            if (adjacent != null)
            {
                _hexBox.Text = "firmware.hex  (Local Folder)";
                return;
            }

            _hexBox.Text = "Built-in Stage 2 Firmware (HT16C21A / Configurable)";
        }

        private void OnBrowseHex(object sender, EventArgs e)
        {
            using (var dlg = new OpenFileDialog())
            {
                dlg.Title = "Select Firmware .hex File";
                dlg.Filter = "Intel HEX Files (*.hex)|*.hex|All Files (*.*)|*.*";
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    _customHexPath = dlg.FileName;
                    UpdateHexDisplay();
                }
            }
        }

        private void RefreshPorts()
        {
            var items = new List<ComPortItem>();
            var wmiMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            try
            {
                using (var searcher = new ManagementObjectSearcher(
                    "SELECT Name FROM Win32_PnPEntity WHERE Name LIKE '%(COM%'"))
                {
                    foreach (ManagementObject obj in searcher.Get())
                    {
                        string name = obj["Name"] as string;
                        if (string.IsNullOrEmpty(name)) continue;
                        Match m = Regex.Match(name, @"\((COM\d+)\)", RegexOptions.IgnoreCase);
                        if (m.Success)
                        {
                            wmiMap[m.Groups[1].Value.ToUpperInvariant()] = name;
                        }
                    }
                }
            }
            catch
            {
                // Fall back to SerialPort.GetPortNames() when WMI is unavailable
            }

            string[] ports = SerialPort.GetPortNames();
            Array.Sort(ports, StringComparer.OrdinalIgnoreCase);

            foreach (string rawPort in ports)
            {
                string port = rawPort.Trim().ToUpperInvariant();
                string desc;
                string display = wmiMap.TryGetValue(port, out desc) ? desc : port;
                int prio = 0;
                if (display.IndexOf("CH340", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    display.IndexOf("USB-SERIAL", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    display.IndexOf("CP210", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    display.IndexOf("FTDI", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    prio = 2;
                }
                else if (display.IndexOf("USB", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    prio = 1;
                }

                items.Add(new ComPortItem(port, display, prio));
            }

            _portCombo.Items.Clear();
            foreach (ComPortItem item in items)
            {
                _portCombo.Items.Add(item);
            }

            if (items.Count > 0)
            {
                int bestIdx = 0;
                for (int i = 1; i < items.Count; i++)
                {
                    if (items[i].Priority > items[bestIdx].Priority) bestIdx = i;
                }
                _portCombo.SelectedIndex = bestIdx;
            }
        }

        private static string ExtractResourceIfNeeded(string resourceName, string targetPath, bool alwaysOverwrite)
        {
            Assembly asm = Assembly.GetExecutingAssembly();
            using (Stream src = asm.GetManifestResourceStream(resourceName))
            {
                if (src == null)
                {
                    throw new InvalidOperationException("Missing embedded resource: " + resourceName);
                }

                if (!alwaysOverwrite && File.Exists(targetPath) && new FileInfo(targetPath).Length == src.Length)
                {
                    return targetPath;
                }

                using (var dst = new FileStream(targetPath, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    src.CopyTo(dst);
                }
            }
            return targetPath;
        }

        private bool PatchHexConfig(string sourceHexPath, string outputHexPath, byte maxScore, byte sleepMinutes)
        {
            string[] lines = File.ReadAllLines(sourceHexPath, Encoding.ASCII);
            var streamBytes = new List<byte>();
            var streamRefs = new List<HexDataRef>();
            var parsedLines = new byte[lines.Length][];

            for (int lineIdx = 0; lineIdx < lines.Length; lineIdx++)
            {
                string line = lines[lineIdx].Trim();
                if (!line.StartsWith(":") || line.Length < 11) continue;

                int byteCount = int.Parse(line.Substring(1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                int recordType = int.Parse(line.Substring(7, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                if (recordType != 0) continue;

                var raw = new byte[4 + byteCount];
                for (int i = 0; i < 4 + byteCount; i++)
                {
                    raw[i] = byte.Parse(line.Substring(1 + i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                }
                parsedLines[lineIdx] = raw;

                for (int b = 0; b < byteCount; b++)
                {
                    streamBytes.Add(raw[4 + b]);
                    streamRefs.Add(new HexDataRef { LineIndex = lineIdx, ByteOffset = 4 + b });
                }
            }

            // Locate 'B','X','C','F' (0x42,0x58,0x43,0x46) followed by [maxScore, sleepMinutes]
            int matchIdx = -1;
            for (int i = 0; i <= streamBytes.Count - 6; i++)
            {
                if (streamBytes[i] == 0x42 &&
                    streamBytes[i + 1] == 0x58 &&
                    streamBytes[i + 2] == 0x43 &&
                    streamBytes[i + 3] == 0x46)
                {
                    matchIdx = i;
                    break;
                }
            }

            if (matchIdx < 0)
            {
                File.Copy(sourceHexPath, outputHexPath, true);
                return false;
            }

            HexDataRef scoreRef = streamRefs[matchIdx + 4];
            HexDataRef sleepRef = streamRefs[matchIdx + 5];
            parsedLines[scoreRef.LineIndex][scoreRef.ByteOffset] = maxScore;
            parsedLines[sleepRef.LineIndex][sleepRef.ByteOffset] = sleepMinutes;

            var touchedLines = new HashSet<int> { scoreRef.LineIndex, sleepRef.LineIndex };
            foreach (int idx in touchedLines)
            {
                byte[] raw = parsedLines[idx];
                int sum = 0;
                for (int i = 0; i < raw.Length; i++) sum += raw[i];
                byte checksum = (byte)((-sum) & 0xFF);

                var sb = new StringBuilder(":");
                for (int i = 0; i < raw.Length; i++) sb.Append(raw[i].ToString("X2"));
                sb.Append(checksum.ToString("X2"));
                lines[idx] = sb.ToString();
            }

            File.WriteAllLines(outputHexPath, lines, Encoding.ASCII);
            return true;
        }

        private void AppendLog(string line)
        {
            if (IsDisposed) return;
            if (InvokeRequired)
            {
                BeginInvoke(new Action<string>(AppendLog), line);
                return;
            }
            _logBox.AppendText(line + Environment.NewLine);
        }

        private void SetUiState(bool flashing, string statusText, Color statusColor)
        {
            if (IsDisposed) return;
            if (InvokeRequired)
            {
                BeginInvoke(new Action<bool, string, Color>(SetUiState), flashing, statusText, statusColor);
                return;
            }
            _isFlashing = flashing;
            _flashBtn.Enabled = !flashing;
            _refreshBtn.Enabled = !flashing;
            _browseBtn.Enabled = !flashing;
            _portCombo.Enabled = !flashing;
            _maxScoreNum.Enabled = !flashing;
            _sleepMinNum.Enabled = !flashing;
            _statusLabel.Text = statusText;
            _statusLabel.ForeColor = statusColor;
        }

        private void OnFlashClick(object sender, EventArgs e)
        {
            if (_isFlashing) return;

            var selected = _portCombo.SelectedItem as ComPortItem;
            if (selected == null)
            {
                MessageBox.Show(this, "No COM port detected. Connect the USB SerialUPDI programmer and click Refresh.",
                    "No Port Found", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            _logBox.Clear();
            SetUiState(true, "Preparing firmware and programmer...", Color.FromArgb(37, 99, 235));

            string port = selected.Port;
            byte maxScore = (byte)_maxScoreNum.Value;
            byte sleepMinutes = (byte)_sleepMinNum.Value;
            System.Threading.ThreadPool.QueueUserWorkItem(_ => RunUpload(port, maxScore, sleepMinutes));
        }

        private void RunUpload(string port, byte maxScore, byte sleepMinutes)
        {
            try
            {
                string workDir = Path.Combine(Path.GetTempPath(), "BeybladeX_Flasher");
                Directory.CreateDirectory(workDir);

                string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                string avrdudeExe = Path.Combine(baseDir, "avrdude.exe");
                if (!File.Exists(avrdudeExe))
                {
                    avrdudeExe = ExtractResourceIfNeeded("avrdude.exe", Path.Combine(workDir, "avrdude.exe"), false);
                }

                string avrdudeConf = Path.Combine(baseDir, "avrdude.conf");
                if (!File.Exists(avrdudeConf))
                {
                    avrdudeConf = ExtractResourceIfNeeded("avrdude.conf", Path.Combine(workDir, "avrdude.conf"), false);
                }

                string sourceHex = !string.IsNullOrEmpty(_customHexPath) && File.Exists(_customHexPath)
                    ? _customHexPath
                    : GetAdjacentHexPath();

                if (sourceHex == null)
                {
                    sourceHex = ExtractResourceIfNeeded("firmware.hex", Path.Combine(workDir, "firmware_base.hex"), true);
                }

                string uploadHex = Path.Combine(workDir, "firmware_upload.hex");
                bool patched = PatchHexConfig(sourceHex, uploadHex, maxScore, sleepMinutes);
                if (patched)
                {
                    AppendLog(string.Format("Config applied -> Max Score: {0}, Auto Screen-Off: {1} min", maxScore, sleepMinutes));
                }
                else
                {
                    AppendLog("Warning: Config marker not found in .hex; uploading without custom settings.");
                }

                string args = string.Format(
                    "-p attiny412 -C \"{0}\" -c serialupdi -b 115200 -P {1} -U flash:w:\"{2}\":i",
                    avrdudeConf, port, uploadHex);

                AppendLog("> avrdude " + args);
                AppendLog("");
                SetUiState(true, "Uploading to ATtiny412 on " + port + "...", Color.FromArgb(37, 99, 235));

                var psi = new ProcessStartInfo
                {
                    FileName = avrdudeExe,
                    Arguments = args,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };

                using (var proc = new Process { StartInfo = psi })
                {
                    proc.OutputDataReceived += (s, ev) => { if (ev.Data != null) AppendLog(ev.Data); };
                    proc.ErrorDataReceived += (s, ev) => { if (ev.Data != null) AppendLog(ev.Data); };

                    proc.Start();
                    proc.BeginOutputReadLine();
                    proc.BeginErrorReadLine();
                    proc.WaitForExit();

                    if (proc.ExitCode == 0)
                    {
                        SetUiState(false, "Upload complete! Disconnect UPDI and reinstall CR2032.", Color.FromArgb(22, 163, 74));
                    }
                    else
                    {
                        SetUiState(false, "Upload failed (Exit Code " + proc.ExitCode + "). Check wiring, COM port, or battery.", Color.FromArgb(220, 38, 38));
                    }
                }
            }
            catch (Exception ex)
            {
                AppendLog("ERROR: " + ex.Message);
                SetUiState(false, "Error: " + ex.Message, Color.FromArgb(220, 38, 38));
            }
        }

        [STAThread]
        public static void Main()
        {
            try { SetProcessDPIAware(); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new FlasherForm());
        }
    }
}
