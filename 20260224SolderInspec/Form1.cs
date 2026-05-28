using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using OpenCvSharp;
using OpenCvSharp.Extensions;

// 曖昧さ回避のエイリアス
using Point = System.Drawing.Point;
using Size = System.Drawing.Size;
using CvPoint = OpenCvSharp.Point;
using CvRect = OpenCvSharp.Rect;
using CvSize = OpenCvSharp.Size;

namespace _20260224SolderInspec
{
    public class Form1 : Form
    {
        private const int STATE_WAITING = 0;
        private const int STATE_STABILIZING = 1;
        private const int STATE_COOLING = 2;

        private TeliCamera _camera;
        private MeasurementCore _measurement;
        private PlcCommunicator _plc;
        private AppSettings _appSettings;

        private PictureBox _pictureBox, _pictureBoxDebug;
        private TabControl _tabControl;
        private Label _lblStatus, _lblBrightness, _lblFps, _lblBigResult, _lblTotal, _lblOk, _lblNg, _lblCurrentHoleDistPx;
        private CheckBox _chkShowOverlay, _chkEnableJigCheck;
        private CheckBox _chkEnableOuterTiltCheck, _chkEnableHoleCheck;
        private ComboBox _cmbTriggerMode, _cmbSaveMode;
        private Button _btnRunToggle;

        // AIナビゲーション用 UI部品
        private ProgressBar _aiProgressBar;
        private Label _lblAiScore;
        private Button _btnTrainAi;

        // チャタリング防止・検査制御パラメータ
        private int _consecutiveOkThreshold = 3;
        private double _passScoreThreshold = 60.0;
        private int _currentOkCount = 0;
        private bool _isPlcInspecting = false;
        private Mat _latestGrayMat;

        // 元のパラメータ変数群
        private bool _isRunning = false, _requestErrorTest = false;
        private NumericUpDown _nudTriggerThreshold, _nudStabilityDuration, _nudResetThreshold;
        private NumericUpDown _nudRoiX, _nudRoiY, _nudRoiW, _nudRoiH;
        private NumericUpDown _nudSaveRoiX, _nudSaveRoiY, _nudSaveRoiW, _nudSaveRoiH;
        private NumericUpDown _nudLogKeepDays, _nudAutoStartCount;
        private int _logKeepDays = 30, _autoStartCount = 3, _missedTriggerCount = 0;
        private bool _wasTriggeredLastFrame = false;
        private NumericUpDown _nudBtmRoiX, _nudBtmRoiY, _nudBtmRoiW, _nudBtmRoiH;
        private NumericUpDown _nudBtmInnerLX, _nudBtmInnerLY, _nudBtmInnerLW, _nudBtmInnerLH;
        private NumericUpDown _nudBtmInnerRX, _nudBtmInnerRY, _nudBtmInnerRW, _nudBtmInnerRH;
        private NumericUpDown _nudHolesX, _nudHolesY, _nudHolesW, _nudHolesH;
        private NumericUpDown _nudMinHoleArea, _nudMaxHoleArea, _nudMinCircularity;
        private NumericUpDown _nudTiltLX, _nudTiltLY, _nudTiltLW, _nudTiltLH;
        private NumericUpDown _nudTiltRX, _nudTiltRY, _nudTiltRW, _nudTiltRH;
        private NumericUpDown _nudThreshOuterL, _nudThreshOuterR;
        private NumericUpDown _nudThreshBtmInnerL, _nudThreshBtmInnerR;
        private NumericUpDown _nudSplitX, _nudSplitY;
        private NumericUpDown _nudThreshTL, _nudThreshTR, _nudThreshBL, _nudThreshBR;
        private NumericUpDown _nudJigLX, _nudJigLY, _nudJigLW, _nudJigLH;
        private NumericUpDown _nudJigRX, _nudJigRY, _nudJigRW, _nudJigRH;
        private NumericUpDown _nudJigTarget, _nudJigTolerance, _nudPixelToMm;
        private NumericUpDown _nudOuterTargetX, _nudOuterOffsetX, _nudOuterTargetA, _nudOuterOffsetA;
        private NumericUpDown _nudTargetXOffset, _nudOffsetTolerance, _nudTargetAngle, _nudAngleTolerance;
        private NumericUpDown _nudActualWidthMm, _nudPlcDelayMs, _nudRetryCount, _nudRetryDelayMs;

        private int _plcDelayMs = 100, _maxRetryCount = 3, _retryDelayMs = 100, _currentRetry = 0;
        private Button _btnCalcRatio;
        private int _currentState = STATE_WAITING;
        private DateTime _stabilityStartTime, _cooldownStartTime;
        private int _cooldownDurationMs = 500;
        private CvRect _roi = new CvRect(300, 200, 100, 100);
        private CvRect _saveRoi = new CvRect(100, 50, 440, 380);
        private bool _requestManualTest = false, _isProcessing = false, _isLoadingConfig = false, _isUiLoaded = false;
        private bool _isMonitoring = false, _plcTriggerReceived = false;
        private int _totalCount = 0, _okCount = 0, _ngCount = 0, _saveMode = 0, _stabilityDurationMs = 300, _pendingSaveResult = -1;
        private bool _triggerOnBright = true;
        private double _triggerThreshold = 100.0, _resetThreshold = 50.0;
        private string _logDirPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Logs");
        private DateTime _lastUiUpdateTime = DateTime.MinValue, _lastFrameProcessTime = DateTime.MinValue, _lastFpsTime = DateTime.Now;
        private bool _isDebugTabActive = false;
        private int _camFrameCount = 0, _procFrameCount = 0, _uiFrameCount = 0;
        private string _currentFpsText = "FPS: --";

        public Form1()
        {
            _appSettings = AppSettings.Load();
            _camera = new TeliCamera();
            _measurement = new MeasurementCore();
            _plc = new PlcCommunicator(_appSettings);

            InitializeCustomUI();
            InitializeAiUI();

            _camera.OnFrameCaptured += Camera_OnFrameCaptured;

            LoadConfig();
            this.Load += Form1_Load;
            this.FormClosing += Form1_FormClosing;
        }

        private void InitializeAiUI()
        {
            _aiProgressBar = new ProgressBar
            {
                Location = new Point(20, 20),
                Size = new Size(300, 40),
                Maximum = 100,
                Style = ProgressBarStyle.Continuous
            };

            _lblAiScore = new Label
            {
                Location = new Point(330, 25),
                Size = new Size(150, 30),
                Font = new Font("Arial", 16, FontStyle.Bold),
                Text = "AI: 0.0 %",
                BackColor = Color.White
            };

            _btnTrainAi = new Button
            {
                Location = new Point(20, 70),
                Size = new Size(150, 40),
                Text = "良品AI学習",
                Font = new Font("Arial", 12, FontStyle.Bold),
                BackColor = Color.LightSkyBlue
            };
            _btnTrainAi.Click += BtnTrainAi_Click;

            this.Controls.Add(_aiProgressBar);
            this.Controls.Add(_lblAiScore);
            this.Controls.Add(_btnTrainAi);
            _aiProgressBar.BringToFront();
            _lblAiScore.BringToFront();
            _btnTrainAi.BringToFront();
        }

        private void UpdateAiScoreUI(double score)
        {
            int scoreInt = (int)Math.Max(0, Math.Min(100, score));
            _aiProgressBar.Value = scoreInt;
            _lblAiScore.Text = $"AI: {score:F1} %";
            _lblAiScore.ForeColor = score >= _passScoreThreshold ? Color.LimeGreen : Color.Black;
        }

        private void BtnTrainAi_Click(object sender, EventArgs e)
        {
            if (_latestGrayMat == null) return;
            using (Mat resizedMat = new Mat())
            {
                Cv2.Resize(_latestGrayMat, resizedMat, new CvSize(_latestGrayMat.Width / 4, _latestGrayMat.Height / 4));
                _measurement.AIEngine.TrainOkModel(resizedMat, _measurement.WeldThreshValue, _measurement.WeldInspectRoi);
            }
            MessageBox.Show("AIが現在の溶接打痕を【良品】として学習しました！\n青枠内でワークを動かしてスコアを確認してください。", "AI学習完了", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void FinalizeInspection(bool isPass)
        {
            _isPlcInspecting = false;
            _currentOkCount = 0;
            if (isPass) { _plc.WriteResult(1); } else { _plc.WriteResult(2); }
            _plc.ClearTrigger();
        }

        private void ProcessPlcTrigger()
        {
            _isPlcInspecting = true;
            _currentOkCount = 0;
        }

        private void InitializeCustomUI()
        {
            this.Text = "Weld Mark Auto Inspection System (AI Engine)";
            this.Size = new Size(1100, 850);
            this.StartPosition = FormStartPosition.CenterScreen;

            _pictureBox = new PictureBox { Location = new Point(10, 10), Size = new Size(640, 480), SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.Black, BorderStyle = BorderStyle.FixedSingle };
            this.Controls.Add(_pictureBox);

            int px = 660;
            _lblStatus = new Label { Text = "Status: STOPPED", Location = new Point(px, 10), AutoSize = true, Font = new Font(this.Font.FontFamily, 14, FontStyle.Bold), ForeColor = Color.Red };
            _lblBrightness = new Label { Text = "Brightness: 0.0", Location = new Point(px, 40), AutoSize = true, Font = new Font(this.Font.FontFamily, 12) };
            _lblFps = new Label { Text = "FPS: --", Location = new Point(px + 180, 40), AutoSize = true, Font = new Font(this.Font.FontFamily, 10, FontStyle.Bold), ForeColor = Color.Blue };
            this.Controls.Add(_lblStatus); this.Controls.Add(_lblBrightness); this.Controls.Add(_lblFps);

            _tabControl = new TabControl { Location = new Point(px, 80), Size = new Size(410, 710), Font = new Font(this.Font.FontFamily, 10) };
            _tabControl.SelectedIndexChanged += (s, e) => { _isDebugTabActive = (_tabControl.SelectedIndex == 3); };
            this.Controls.Add(_tabControl);

            TabPage t1 = new TabPage("運用 (Main)"); InitializeMainTab(t1); _tabControl.TabPages.Add(t1);
            TabPage t2 = new TabPage("設定 (Settings)") { AutoScroll = true }; InitializeSettingsTab(t2); _tabControl.TabPages.Add(t2);
            TabPage t3 = new TabPage("検査設定 (Inspection)") { AutoScroll = true }; InitializeInspectionTab(t3); _tabControl.TabPages.Add(t3);
            TabPage t4 = new TabPage("画像確認 (Debug)") { AutoScroll = true }; InitializeDebugTab(t4); _tabControl.TabPages.Add(t4);
        }

        private void InitializeMainTab(TabPage tab)
        {
            int y = 10;
            _btnRunToggle = new Button { Text = "▶ 運転開始 (START)", Location = new Point(10, y), Size = new Size(370, 60), BackColor = Color.LightGreen, Font = new Font(this.Font.FontFamily, 16, FontStyle.Bold) };
            _btnRunToggle.Click += (s, e) => {
                _isRunning = !_isRunning;
                _missedTriggerCount = 0;
                if (_isRunning) { _btnRunToggle.Text = "■ 運転停止 (STOP)"; _btnRunToggle.BackColor = Color.Salmon; _currentState = STATE_WAITING; SafeInvoke(() => lblStateUpdate("READY", Color.LightGray)); }
                else { _btnRunToggle.Text = "▶ 運転開始 (START)"; _btnRunToggle.BackColor = Color.LightGreen; _currentState = STATE_WAITING; SafeInvoke(() => lblStateUpdate("STOPPED", Color.DarkGray)); }
            };
            tab.Controls.Add(_btnRunToggle); y += 75;
            _chkShowOverlay = new CheckBox { Text = "計測パラメータを表示する", Location = new Point(10, y), AutoSize = true, Checked = true };
            tab.Controls.Add(_chkShowOverlay); y += 30;
            _lblBigResult = new Label { Text = "STOPPED", Location = new Point(10, y), Size = new Size(370, 80), TextAlign = ContentAlignment.MiddleCenter, Font = new Font(this.Font.FontFamily, 36, FontStyle.Bold), BackColor = Color.DarkGray };
            tab.Controls.Add(_lblBigResult); y += 95;
            GroupBox gp = new GroupBox { Text = "生産カウンター", Location = new Point(10, y), Size = new Size(370, 110) };
            _lblTotal = new Label { Text = "総検査数 : 0", Location = new Point(20, 25), AutoSize = true };
            _lblOk = new Label { Text = "良品 (OK): 0", Location = new Point(20, 50), AutoSize = true, ForeColor = Color.Green, Font = new Font(this.Font, FontStyle.Bold) };
            _lblNg = new Label { Text = "不良 (NG): 0", Location = new Point(20, 75), AutoSize = true, ForeColor = Color.Red, Font = new Font(this.Font, FontStyle.Bold) };
            gp.Controls.Add(_lblTotal); gp.Controls.Add(_lblOk); gp.Controls.Add(_lblNg);
            tab.Controls.Add(gp); y += 120;
            Button btnReset = new Button { Text = "カウンターリセット", Location = new Point(10, y), Size = new Size(370, 30) };
            btnReset.Click += (s, e) => { _totalCount = _okCount = _ngCount = 0; UpdateCounterDisplay(); };
            tab.Controls.Add(btnReset); y += 45;
            Button btnTest = new Button { Text = "手動検査テスト", Location = new Point(10, y), Size = new Size(180, 50), BackColor = Color.LightSkyBlue, Font = new Font(this.Font.FontFamily, 10, FontStyle.Bold) };
            btnTest.Click += (s, e) => _requestManualTest = true; tab.Controls.Add(btnTest);
            Button btnTestNg = new Button { Text = "強制NGテスト", Location = new Point(200, y), Size = new Size(180, 50), BackColor = Color.Orange, Font = new Font(this.Font.FontFamily, 10, FontStyle.Bold) };
            btnTestNg.Click += (s, e) => _requestErrorTest = true; tab.Controls.Add(btnTestNg);
        }

        private void InitializeSettingsTab(TabPage tab)
        {
            int y = 10, lw = 150, cw = 100, lh = 28;
            void AddN(string txt, ref NumericUpDown n, decimal min, decimal max, decimal val, int dp = 0, decimal step = 1M)
            {
                tab.Controls.Add(new Label { Text = txt, Location = new Point(10, y + 2), Size = new Size(lw, 20) });
                decimal safeVal = Math.Max(min, Math.Min(max, val));
                n = new NumericUpDown { Location = new Point(10 + lw, y), Size = new Size(cw, 20), Minimum = min, Maximum = max, Value = safeVal, DecimalPlaces = dp, Increment = step };
                n.ValueChanged += (s, e) => UpdateSettingsFromUI(); tab.Controls.Add(n); y += lh;
            }

            tab.Controls.Add(new Label { Text = "--- システム動作モード ---", Location = new Point(10, y), AutoSize = true, ForeColor = Color.Red }); y += 22;
            ComboBox cmbAppMode = new ComboBox { Location = new Point(10 + lw, y), Size = new Size(cw + 50, 25), DropDownStyle = ComboBoxStyle.DropDownList };
            cmbAppMode.Items.AddRange(new object[] { "Visual (カメラ輝度自動)", "Plc (ネットワーク指令)" });
            cmbAppMode.SelectedIndex = _appSettings.TriggerMode == "Visual" ? 0 : 1;
            cmbAppMode.SelectedIndexChanged += (s, e) => { _appSettings.TriggerMode = cmbAppMode.SelectedIndex == 0 ? "Visual" : "Plc"; _appSettings.Save(); };
            tab.Controls.Add(new Label { Text = "検査トリガー元:", Location = new Point(10, y + 2), Size = new Size(lw, 20) }); tab.Controls.Add(cmbAppMode); y += lh;

            AddN("PLC Delay(待機) ms:", ref _nudPlcDelayMs, 0, 5000, _plcDelayMs); y += 10;
            tab.Controls.Add(new Label { Text = "--- ポカヨケ (自動起動) 設定 ---", Location = new Point(10, y), AutoSize = true, ForeColor = Color.Purple }); y += 22;
            AddN("自動起動トリガー回数:", ref _nudAutoStartCount, 0, 100, _autoStartCount);
            tab.Controls.Add(new Label { Text = "※0で無効。指定回数トリガーが来たら自動で運転開始します", Location = new Point(10, y), AutoSize = true, ForeColor = Color.Gray }); y += 20;

            tab.Controls.Add(new Label { Text = "--- 検査リトライ設定 (煙対策) ---", Location = new Point(10, y), AutoSize = true, ForeColor = Color.Red }); y += 22;
            AddN("最大リトライ回数:", ref _nudRetryCount, 0, 10, _maxRetryCount);
            AddN("リトライ間隔(ms):", ref _nudRetryDelayMs, 0, 5000, _retryDelayMs); y += 10;

            tab.Controls.Add(new Label { Text = "--- トリガー設定 ---", Location = new Point(10, y), AutoSize = true, ForeColor = Color.Blue }); y += 22;
            _cmbTriggerMode = new ComboBox { Location = new Point(10 + lw, y), Size = new Size(cw, 25), DropDownStyle = ComboBoxStyle.DropDownList };
            _cmbTriggerMode.Items.AddRange(new object[] { "明転 (>)", "暗転 (<)" });
            _cmbTriggerMode.SelectedIndex = _triggerOnBright ? 0 : 1;
            _cmbTriggerMode.SelectedIndexChanged += (s, e) => { if (!_isLoadingConfig) _triggerOnBright = _cmbTriggerMode.SelectedIndex == 0; };
            tab.Controls.Add(new Label { Text = "Visual Trigger:", Location = new Point(10, y + 2), Size = new Size(lw, 20) }); tab.Controls.Add(_cmbTriggerMode); y += lh;

            AddN("Trigger Thresh:", ref _nudTriggerThreshold, 0, 255, (decimal)_triggerThreshold, 1, 0.5M);
            AddN("Stability (ms):", ref _nudStabilityDuration, 0, 5000, _stabilityDurationMs);
            AddN("Reset Thresh:", ref _nudResetThreshold, 0, 255, (decimal)_resetThreshold, 1, 0.5M); y += 10;

            tab.Controls.Add(new Label { Text = "--- 輝度監視 ROI 設定 ---", Location = new Point(10, y), AutoSize = true, ForeColor = Color.Blue }); y += 22;
            AddN("ROI X:", ref _nudRoiX, 0, 3000, _roi.X); AddN("ROI Y:", ref _nudRoiY, 0, 3000, _roi.Y);
            AddN("ROI W:", ref _nudRoiW, 1, 3000, _roi.Width); AddN("ROI H:", ref _nudRoiH, 1, 3000, _roi.Height); y += 10;

            tab.Controls.Add(new Label { Text = "--- 画像・ログ保存設定 ---", Location = new Point(10, y), AutoSize = true, ForeColor = Color.Blue }); y += 22;
            _cmbSaveMode = new ComboBox { Location = new Point(10 + lw, y), Size = new Size(cw + 50, 25), DropDownStyle = ComboBoxStyle.DropDownList };
            _cmbSaveMode.Items.AddRange(new object[] { "0: 保存しない", "1: NGのみ保存", "2: 全て保存" });
            _cmbSaveMode.SelectedIndex = _saveMode;
            _cmbSaveMode.SelectedIndexChanged += (s, e) => { if (!_isLoadingConfig) _saveMode = _cmbSaveMode.SelectedIndex; };
            tab.Controls.Add(new Label { Text = "画像保存モード:", Location = new Point(10, y + 2), Size = new Size(lw, 20) }); tab.Controls.Add(_cmbSaveMode); y += lh;

            AddN("ログ保存期間(日) ※0で無期限:", ref _nudLogKeepDays, 0, 3650, _logKeepDays);
            AddN("Save ROI X:", ref _nudSaveRoiX, 0, 3000, _saveRoi.X); AddN("Save ROI Y:", ref _nudSaveRoiY, 0, 3000, _saveRoi.Y);
            AddN("Save ROI W:", ref _nudSaveRoiW, 1, 3000, _saveRoi.Width); AddN("Save ROI H:", ref _nudSaveRoiH, 1, 3000, _saveRoi.Height); y += 20;

            Button btnSave = new Button { Text = "設定を保存する (Save)", Location = new Point(10, y), Size = new Size(360, 40), BackColor = Color.LightGreen };
            btnSave.Click += (s, e) => { SaveConfig(); MessageBox.Show("保存しました。"); }; tab.Controls.Add(btnSave);
        }

        private void InitializeInspectionTab(TabPage tab)
        {
            int y = 10, lw = 160, cw = 100, lh = 28;
            void AddN(string txt, ref NumericUpDown n, decimal min, decimal max, decimal val, int dp = 0, decimal step = 1M)
            {
                tab.Controls.Add(new Label { Text = txt, Location = new Point(10, y + 2), Size = new Size(lw, 20) });
                decimal safeVal = Math.Max(min, Math.Min(max, val));
                n = new NumericUpDown { Location = new Point(10 + lw, y), Size = new Size(cw, 20), Minimum = min, Maximum = max, Value = safeVal, DecimalPlaces = dp, Increment = step };
                n.ValueChanged += (s, e) => UpdateSettingsFromUI(); tab.Controls.Add(n); y += lh;
            }
            void AddRect(string txt, ref NumericUpDown nx, ref NumericUpDown ny, ref NumericUpDown nw, ref NumericUpDown nh, CvRect r)
            {
                tab.Controls.Add(new Label { Text = txt, Location = new Point(10, y + 2), Size = new Size(110, 20) });
                int sx = 120, step = 65, boxW = 60;
                nx = new NumericUpDown { Location = new Point(sx, y), Size = new Size(boxW, 20), Minimum = 0, Maximum = 9999, Value = Math.Max(0, Math.Min(9999, r.X)) };
                ny = new NumericUpDown { Location = new Point(sx + step, y), Size = new Size(boxW, 20), Minimum = 0, Maximum = 9999, Value = Math.Max(0, Math.Min(9999, r.Y)) };
                nw = new NumericUpDown { Location = new Point(sx + step * 2, y), Size = new Size(boxW, 20), Minimum = 1, Maximum = 9999, Value = Math.Max(1, Math.Min(9999, r.Width)) };
                nh = new NumericUpDown { Location = new Point(sx + step * 3, y), Size = new Size(boxW, 20), Minimum = 1, Maximum = 9999, Value = Math.Max(1, Math.Min(9999, r.Height)) };
                nx.ValueChanged += (s, e) => UpdateSettingsFromUI(); ny.ValueChanged += (s, e) => UpdateSettingsFromUI();
                nw.ValueChanged += (s, e) => UpdateSettingsFromUI(); nh.ValueChanged += (s, e) => UpdateSettingsFromUI();
                tab.Controls.Add(nx); tab.Controls.Add(ny); tab.Controls.Add(nw); tab.Controls.Add(nh); y += lh;
            }

            tab.Controls.Add(new Label { Text = "--- 【AI溶接検査】 パラメータ設定 ---", Location = new Point(10, y), AutoSize = true, ForeColor = Color.Teal, Font = new Font(this.Font, FontStyle.Bold) }); y += 22;

            AddRect("AI検査ROI(青):", ref _nudTiltLX, ref _nudTiltLY, ref _nudTiltLW, ref _nudTiltLH, _measurement.WeldInspectRoi);
            y += 20;

            _nudTiltRX = new NumericUpDown { Maximum = 9999, Minimum = -9999, Value = 1, Visible = false }; _nudTiltRY = new NumericUpDown { Maximum = 9999, Minimum = -9999, Value = 1, Visible = false }; _nudTiltRW = new NumericUpDown { Maximum = 9999, Minimum = 1, Value = 1, Visible = false }; _nudTiltRH = new NumericUpDown { Maximum = 9999, Minimum = 1, Value = 1, Visible = false };
            _nudOuterTargetX = new NumericUpDown { Maximum = 9999, Minimum = -9999, Value = 0, Visible = false }; _nudOuterOffsetX = new NumericUpDown { Maximum = 9999, Minimum = -9999, Value = 1, Visible = false }; _nudOuterTargetA = new NumericUpDown { Maximum = 9999, Minimum = -9999, Value = 0, Visible = false }; _nudOuterOffsetA = new NumericUpDown { Maximum = 9999, Minimum = -9999, Value = 1, Visible = false };
            _nudHolesX = new NumericUpDown { Maximum = 9999, Minimum = -9999, Value = 1, Visible = false }; _nudHolesY = new NumericUpDown { Maximum = 9999, Minimum = -9999, Value = 1, Visible = false }; _nudHolesW = new NumericUpDown { Maximum = 9999, Minimum = 1, Value = 1, Visible = false }; _nudHolesH = new NumericUpDown { Maximum = 9999, Minimum = 1, Value = 1, Visible = false };
            _nudMinHoleArea = new NumericUpDown { Maximum = 9999999, Minimum = 0, Value = 1, Visible = false }; _nudMaxHoleArea = new NumericUpDown { Maximum = 9999999, Minimum = 0, Value = 10, Visible = false }; _nudMinCircularity = new NumericUpDown { Maximum = 9999, Minimum = -9999, DecimalPlaces = 2, Value = (decimal)0.1, Visible = false };
            _nudTargetXOffset = new NumericUpDown { Maximum = 9999, Minimum = -9999, Value = 0, Visible = false }; _nudOffsetTolerance = new NumericUpDown { Maximum = 9999, Minimum = -9999, Value = 1, Visible = false }; _nudTargetAngle = new NumericUpDown { Maximum = 9999, Minimum = -9999, Value = 0, Visible = false }; _nudAngleTolerance = new NumericUpDown { Maximum = 9999, Minimum = -9999, Value = 1, Visible = false };
            _nudJigLX = new NumericUpDown { Maximum = 9999, Minimum = -9999, Value = 1, Visible = false }; _nudJigLY = new NumericUpDown { Maximum = 9999, Minimum = -9999, Value = 1, Visible = false }; _nudJigLW = new NumericUpDown { Maximum = 9999, Minimum = 1, Value = 1, Visible = false }; _nudJigLH = new NumericUpDown { Maximum = 9999, Minimum = 1, Value = 1, Visible = false };
            _nudJigRX = new NumericUpDown { Maximum = 9999, Minimum = -9999, Value = 1, Visible = false }; _nudJigRY = new NumericUpDown { Maximum = 9999, Minimum = -9999, Value = 1, Visible = false }; _nudJigRW = new NumericUpDown { Maximum = 9999, Minimum = 1, Value = 1, Visible = false }; _nudJigRH = new NumericUpDown { Maximum = 9999, Minimum = 1, Value = 1, Visible = false };
            _nudJigTarget = new NumericUpDown { Maximum = 9999, Minimum = -9999, Value = 1, Visible = false }; _nudJigTolerance = new NumericUpDown { Maximum = 9999, Minimum = -9999, Value = 1, Visible = false };
            _nudBtmRoiX = new NumericUpDown { Maximum = 9999, Minimum = -9999, Value = 1, Visible = false }; _nudBtmRoiY = new NumericUpDown { Maximum = 9999, Minimum = -9999, Value = 1, Visible = false }; _nudBtmRoiW = new NumericUpDown { Maximum = 9999, Minimum = 1, Value = 1, Visible = false }; _nudBtmRoiH = new NumericUpDown { Maximum = 9999, Minimum = 1, Value = 1, Visible = false };
            _nudBtmInnerLX = new NumericUpDown { Maximum = 9999, Minimum = -9999, Value = 1, Visible = false }; _nudBtmInnerLY = new NumericUpDown { Maximum = 9999, Minimum = -9999, Value = 1, Visible = false }; _nudBtmInnerLW = new NumericUpDown { Maximum = 9999, Minimum = 1, Value = 1, Visible = false }; _nudBtmInnerLH = new NumericUpDown { Maximum = 9999, Minimum = 1, Value = 1, Visible = false };
            _nudBtmInnerRX = new NumericUpDown { Maximum = 9999, Minimum = -9999, Value = 1, Visible = false }; _nudBtmInnerRY = new NumericUpDown { Maximum = 9999, Minimum = -9999, Value = 1, Visible = false }; _nudBtmInnerRW = new NumericUpDown { Maximum = 9999, Minimum = 1, Value = 1, Visible = false }; _nudBtmInnerRH = new NumericUpDown { Maximum = 9999, Minimum = 1, Value = 1, Visible = false };
            _nudActualWidthMm = new NumericUpDown { Maximum = 9999, Minimum = -9999, Value = 50, Visible = false }; _nudPixelToMm = new NumericUpDown { Maximum = 9999, Minimum = -9999, DecimalPlaces = 3, Value = (decimal)0.1, Visible = false };
        }

        private void InitializeDebugTab(TabPage tab)
        {
            int y = 10, lw = 150, cw = 100, lh = 28;
            void AddN(string txt, ref NumericUpDown n, decimal min, decimal max, decimal val, int dp = 0, decimal step = 1M)
            {
                tab.Controls.Add(new Label { Text = txt, Location = new Point(10, y + 2), Size = new Size(lw, 20) });
                decimal safeVal = Math.Max(min, Math.Min(max, val));
                n = new NumericUpDown { Location = new Point(10 + lw, y), Size = new Size(cw, 20), Minimum = min, Maximum = max, Value = safeVal, DecimalPlaces = dp, Increment = step };
                n.ValueChanged += (s, e) => UpdateSettingsFromUI(); tab.Controls.Add(n); y += lh;
            }

            _pictureBoxDebug = new PictureBox { Location = new Point(10, y), Size = new Size(380, 280), SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.Black, BorderStyle = BorderStyle.FixedSingle };
            tab.Controls.Add(_pictureBoxDebug); y += 300;

            tab.Controls.Add(new Label { Text = "--- ★AI溶接検査(青枠内) 専用閾値 ---", Location = new Point(10, y), AutoSize = true, ForeColor = Color.Teal, Font = new Font(this.Font, FontStyle.Bold) }); y += 22;
            AddN("AI二値化 閾値:", ref _nudThreshOuterL, 0, 255, _measurement.WeldThreshValue, 0, 1M);
            y += 10;

            _nudThreshOuterR = new NumericUpDown { Maximum = 9999, Minimum = -9999, Value = 100, Visible = false };
            _nudThreshBtmInnerL = new NumericUpDown { Maximum = 9999, Minimum = -9999, Value = 51, Visible = false }; _nudThreshBtmInnerR = new NumericUpDown { Maximum = 9999, Minimum = -9999, Value = 51, Visible = false };
            _nudSplitX = new NumericUpDown { Maximum = 9999, Minimum = -9999, Value = 320, Visible = false }; _nudSplitY = new NumericUpDown { Maximum = 9999, Minimum = -9999, Value = 240, Visible = false };
            _nudThreshTL = new NumericUpDown { Maximum = 9999, Minimum = -9999, Value = 12, Visible = false }; _nudThreshTR = new NumericUpDown { Maximum = 9999, Minimum = -9999, Value = 12, Visible = false };
            _nudThreshBL = new NumericUpDown { Maximum = 9999, Minimum = -9999, Value = 51, Visible = false }; _nudThreshBR = new NumericUpDown { Maximum = 9999, Minimum = -9999, Value = 51, Visible = false };
        }

        private void Form1_Load(object sender, EventArgs e)
        {
            _isUiLoaded = true;
            if (_camera.Initialize()) _camera.StartCapture();
            _ = MonitorPlcTriggerAsync();
            Task.Run(() => DeleteOldLogs());
            RestoreDailyCounter();
        }

        private void Form1_FormClosing(object sender, FormClosingEventArgs e)
        {
            _isMonitoring = false; _isUiLoaded = false; _camera.StopCapture(); _camera.Dispose(); _plc.Disconnect(); SaveConfig();
        }

        private void Camera_OnFrameCaptured(object sender, Mat frame)
        {
            if (!_isUiLoaded || this.IsDisposed || frame == null || frame.Empty()) return;

            if (_latestGrayMat != null) _latestGrayMat.Dispose();
            _latestGrayMat = frame.Clone();

            _camFrameCount++;
            if ((DateTime.Now - _lastFpsTime).TotalMilliseconds >= 1000)
            {
                _currentFpsText = $"FPS: Cam:{_camFrameCount} / Proc:{_procFrameCount} / UI:{_uiFrameCount}";
                _camFrameCount = 0; _procFrameCount = 0; _uiFrameCount = 0; _lastFpsTime = DateTime.Now;
            }

            double limitMs = 33.0;
            if (!_isRunning && _autoStartCount == 0) limitMs = 200.0; else if (_appSettings.TriggerMode == "Plc" && !_isRunning) limitMs = 200.0;
            bool hasForceAction = _plcTriggerReceived || _requestManualTest || _requestErrorTest || _pendingSaveResult != -1;
            if (!hasForceAction && (DateTime.Now - _lastFrameProcessTime).TotalMilliseconds < limitMs) { frame.Dispose(); return; }
            if (_isProcessing) { frame.Dispose(); return; }

            _isProcessing = true; _lastFrameProcessTime = DateTime.Now;

            Task.Run(() => {
                try
                {
                    _procFrameCount++; bool isDebug = _isDebugTabActive; double b = 0;

                    if (_appSettings.TriggerMode == "Visual" || _isRunning || _autoStartCount > 0)
                        b = _measurement.CalculateBrightness(frame, _roi);

                    _measurement.RunMeasurement(null, frame, out Mat dummyDisp);
                    double currentScore = _measurement.CurrentConfidence;
                    dummyDisp.Dispose();

                    if (_isPlcInspecting)
                    {
                        if (currentScore >= _passScoreThreshold)
                        {
                            _currentOkCount++;
                            if (_currentOkCount >= _consecutiveOkThreshold) FinalizeInspection(true);
                        }
                        else
                        {
                            _currentOkCount = 0;
                        }
                    }

                    // ★変更点：引数を frame のみに変更（AI青枠の中身だけを自動表示するため）
                    if (isDebug) _measurement.UpdateDebugImageRealtime(frame);

                    bool forceUiUpdate = false;

                    if (_requestManualTest) { _requestManualTest = false; int manualResult = _measurement.Inspect(frame, _saveRoi, isDebug); SafeInvoke(() => UpdateResultDisplay(manualResult, true)); _pendingSaveResult = manualResult; forceUiUpdate = true; }
                    if (_requestErrorTest) { _requestErrorTest = false; int forceNgResult = 2; _plc.SendResult(false); if (_appSettings.TriggerMode == "Plc") Task.Run(() => _plc.WriteDevice(_appSettings.ReadDeviceAddress, 0)); SafeInvoke(() => UpdateResultDisplay(forceNgResult, true)); _pendingSaveResult = forceNgResult; forceUiUpdate = true; }

                    UpdateStateMachine(frame, b, isDebug);
                    if (_pendingSaveResult != -1) forceUiUpdate = true;
                    double uiLimitMs = _isRunning ? 66.0 : 200.0;

                    if (forceUiUpdate || (DateTime.Now - _lastUiUpdateTime).TotalMilliseconds > uiLimitMs)
                    {
                        _lastUiUpdateTime = DateTime.Now;
                        SafeBeginInvoke(() => {
                            _uiFrameCount++;
                            UpdateUIDisplay(frame, b, isDebug);
                            UpdateAiScoreUI(currentScore);
                            frame.Dispose();
                            _isProcessing = false;
                        });
                    }
                    else
                    {
                        frame.Dispose(); _isProcessing = false;
                    }
                }
                catch { if (frame != null && !frame.IsDisposed) frame.Dispose(); _isProcessing = false; }
            });
        }

        private void UpdateStateMachine(Mat frame, double b, bool isDebug)
        {
            bool rawTriggered = (_appSettings.TriggerMode == "Plc" ? _plcTriggerReceived : (_triggerOnBright ? (b > _triggerThreshold) : (b < _triggerThreshold)));
            bool isReset = (_appSettings.TriggerMode == "Plc" ? false : (_triggerOnBright ? (b < _resetThreshold) : (b > _resetThreshold)));
            bool isTriggerEdge = rawTriggered && !_wasTriggeredLastFrame; _wasTriggeredLastFrame = rawTriggered;

            if (!_isRunning)
            {
                if (isTriggerEdge)
                {
                    if (_autoStartCount > 0)
                    {
                        _missedTriggerCount++;
                        if (_missedTriggerCount >= _autoStartCount) { _isRunning = true; _missedTriggerCount = 0; SafeInvoke(() => { _btnRunToggle.Text = "■ 運転停止 (STOP)"; _btnRunToggle.BackColor = Color.Salmon; }); }
                        else { SafeInvoke(() => lblStateUpdate($"STARTING SOON... ({_missedTriggerCount}/{_autoStartCount})", Color.Orange)); if (_appSettings.TriggerMode == "Plc") { _plcTriggerReceived = false; _plc.SendResult(true); Task.Run(() => _plc.WriteDevice(_appSettings.ReadDeviceAddress, 0)); } return; }
                    }
                    else { if (_appSettings.TriggerMode == "Plc") { _plcTriggerReceived = false; _plc.SendResult(true); Task.Run(() => _plc.WriteDevice(_appSettings.ReadDeviceAddress, 0)); } return; }
                }
                else return;
            }

            switch (_currentState)
            {
                case STATE_WAITING:
                    if (rawTriggered)
                    {
                        _currentRetry = 0;
                        if (_appSettings.TriggerMode == "Plc") { _plcTriggerReceived = false; _currentState = STATE_STABILIZING; _stabilityStartTime = DateTime.Now; SafeInvoke(() => lblStateUpdate("DELAYING...", Color.Yellow)); }
                        else { if (isTriggerEdge) { _currentState = STATE_STABILIZING; _stabilityStartTime = DateTime.Now; SafeInvoke(() => lblStateUpdate("TESTING...", Color.Yellow)); } }
                    }
                    break;
                case STATE_STABILIZING:
                    if (_appSettings.TriggerMode == "Plc")
                    {
                        double targetDelay = _currentRetry == 0 ? _plcDelayMs : _retryDelayMs;
                        if ((DateTime.Now - _stabilityStartTime).TotalMilliseconds > targetDelay)
                        {
                            int inspectResult = _measurement.Inspect(frame, _saveRoi, isDebug);
                            if (inspectResult == 1 || _currentRetry >= _maxRetryCount) { ProcessInspectionResult(inspectResult, b); _currentState = STATE_COOLING; _cooldownStartTime = DateTime.Now; }
                            else { _currentRetry++; _stabilityStartTime = DateTime.Now; SafeInvoke(() => lblStateUpdate($"RETRY {_currentRetry}/{_maxRetryCount}", Color.Orange)); }
                        }
                    }
                    else
                    {
                        if (isReset) { _currentState = STATE_WAITING; SafeInvoke(() => lblStateUpdate("READY", Color.LightGray)); }
                        else
                        {
                            double targetDelay = _currentRetry == 0 ? _stabilityDurationMs : _retryDelayMs;
                            if ((DateTime.Now - _stabilityStartTime).TotalMilliseconds > targetDelay)
                            {
                                int inspectResult = _measurement.Inspect(frame, _saveRoi, isDebug);
                                if (inspectResult == 1 || _currentRetry >= _maxRetryCount) { ProcessInspectionResult(inspectResult, b); _currentState = STATE_COOLING; _cooldownStartTime = DateTime.Now; }
                                else { _currentRetry++; _stabilityStartTime = DateTime.Now; SafeInvoke(() => lblStateUpdate($"RETRY {_currentRetry}/{_maxRetryCount}", Color.Orange)); }
                            }
                        }
                    }
                    break;
                case STATE_COOLING:
                    if ((DateTime.Now - _cooldownStartTime).TotalMilliseconds > _cooldownDurationMs)
                        if (_appSettings.TriggerMode == "Plc" || isReset) { _currentState = STATE_WAITING; SafeInvoke(() => lblStateUpdate("READY", Color.LightGray)); }
                    break;
            }
        }

        private void AppendDailyLog(int result, double brightness)
        {
            try
            {
                string dir = Path.Combine(_logDirPath, DateTime.Now.ToString("yyyyMMdd"));
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                string logFile = Path.Combine(dir, "InspectionLog.csv");
                bool isNewFile = !File.Exists(logFile);
                using (StreamWriter sw = new StreamWriter(logFile, true, System.Text.Encoding.UTF8))
                {
                    if (isNewFile) { sw.WriteLine("時刻,判定,総検査数,良品数(OK),不良数(NG),トリガー時輝度(実測値)"); }
                    string resStr = (result == 1) ? "OK" : "NG";
                    sw.WriteLine($"{DateTime.Now:HH:mm:ss},{resStr},{_totalCount},{_okCount},{_ngCount},{brightness:F2}");
                }
            }
            catch { }
        }

        private void RestoreDailyCounter() { try { string logFile = Path.Combine(_logDirPath, DateTime.Now.ToString("yyyyMMdd"), "InspectionLog.csv"); if (File.Exists(logFile)) { var lines = File.ReadAllLines(logFile).Where(l => !string.IsNullOrWhiteSpace(l)).ToList(); if (lines.Count > 1) { var cols = lines.Last().Split(','); if (cols.Length >= 5) { int.TryParse(cols[2], out _totalCount); int.TryParse(cols[3], out _okCount); int.TryParse(cols[4], out _ngCount); } } } SafeInvoke(() => UpdateCounterDisplay()); } catch { } }
        private void DeleteOldLogs() { if (_logKeepDays <= 0) return; try { if (!Directory.Exists(_logDirPath)) return; DateTime thresholdDate = DateTime.Now.Date.AddDays(-_logKeepDays); var dirs = Directory.GetDirectories(_logDirPath); foreach (var dir in dirs) { string dirName = new DirectoryInfo(dir).Name; if (DateTime.TryParseExact(dirName, "yyyyMMdd", null, System.Globalization.DateTimeStyles.None, out DateTime dirDate)) { if (dirDate.Date < thresholdDate) Directory.Delete(dir, true); } } } catch { } }
        private async Task MonitorPlcTriggerAsync() { _isMonitoring = true; while (_isMonitoring && !this.IsDisposed) { if (_appSettings.TriggerMode == "Plc") { if (!_plc.IsConnected) await Task.Run(() => _plc.Connect()); if (!_plc.IsConnected) await Task.Delay(1000); else { int triggerValue = await Task.Run(() => _plc.ReadDevice(_appSettings.ReadDeviceAddress)); if (triggerValue == 1) _plcTriggerReceived = true; } } int delayMs = _appSettings.InspectionIntervalMs; if (delayMs <= 0) delayMs = 10; await Task.Delay(delayMs); } }
        private void SafeInvoke(Action action) { if (!_isUiLoaded || this.IsDisposed || !this.IsHandleCreated || this.Disposing) return; try { this.Invoke(new MethodInvoker(action)); } catch { } }
        private void SafeBeginInvoke(Action action) { if (!_isUiLoaded || this.IsDisposed || !this.IsHandleCreated || this.Disposing) return; try { this.BeginInvoke(new MethodInvoker(action)); } catch { } }
        private void lblStateUpdate(string text, Color color) { if (_lblBigResult != null && !_lblBigResult.IsDisposed) { _lblBigResult.Text = text; _lblBigResult.BackColor = color; } }
        private void ProcessInspectionResult(int inspectResult, double brightness) { _plc.SendResult(inspectResult == 1); if (_appSettings.TriggerMode == "Plc") Task.Run(() => _plc.WriteDevice(_appSettings.ReadDeviceAddress, 0)); SafeInvoke(() => UpdateResultDisplay(inspectResult, false, brightness)); _pendingSaveResult = inspectResult; }

        private void UpdateUIDisplay(Mat frame, double b, bool isDebug)
        {
            if (!_isUiLoaded || this.IsDisposed) return;
            using (Mat disp = new Mat())
            {
                if (frame.Channels() == 1) Cv2.CvtColor(frame, disp, ColorConversionCodes.GRAY2BGR); else frame.CopyTo(disp);

                // ★復活：AIの青枠をフル画像上に明示
                if (_chkShowOverlay.Checked)
                {
                    Cv2.Rectangle(disp, _roi, Scalar.Yellow, 2);
                    Cv2.Rectangle(disp, _saveRoi, Scalar.LightSkyBlue, 1);
                    Cv2.Rectangle(disp, _measurement.WeldInspectRoi, Scalar.Blue, 2);
                }

                if (_pendingSaveResult != -1) { if (_saveMode == 2 || (_saveMode == 1 && _pendingSaveResult != 1)) SaveInspectionImage(disp, _pendingSaveResult); _pendingSaveResult = -1; }
                Bitmap bmp = BitmapConverter.ToBitmap(disp); Image old = _pictureBox.Image; _pictureBox.Image = bmp; old?.Dispose();
            }

            if (isDebug)
            {
                using (Mat binImg = new Mat())
                {
                    _measurement.GetDebugImage(binImg);
                    if (!binImg.Empty())
                    {
                        Bitmap bmpD = BitmapConverter.ToBitmap(binImg);
                        Image oldD = _pictureBoxDebug.Image;
                        _pictureBoxDebug.Image = bmpD;
                        oldD?.Dispose();
                    }
                }
            }

            if (_lblStatus != null && !_lblStatus.IsDisposed) { if (!_isRunning) { _lblStatus.Text = "Status: STOPPED"; _lblStatus.ForeColor = Color.Red; } else { _lblStatus.Text = "Status: " + (_currentState == 0 ? "WAITING" : (_currentState == 1 ? "STABILIZING" : "COOLING")); _lblStatus.ForeColor = _currentState == 0 ? Color.Gray : (_currentState == 1 ? Color.Goldenrod : Color.LimeGreen); } }
            if (_lblBrightness != null && !_lblBrightness.IsDisposed) _lblBrightness.Text = "Brightness: " + b.ToString("F1");
            if (_lblFps != null && !_lblFps.IsDisposed) _lblFps.Text = _currentFpsText;
        }

        private void SaveInspectionImage(Mat img, int res) { try { Mat imgToSave = img.Clone(); Task.Run(() => { try { string dir = Path.Combine(_logDirPath, DateTime.Now.ToString("yyyyMMdd")); if (!Directory.Exists(dir)) Directory.CreateDirectory(dir); string resStr = (res == 1) ? "OK" : "NG"; string fileName = string.Format("{0:HHmmss_fff}_{1}.jpg", DateTime.Now, resStr); string path = Path.Combine(dir, fileName); CvRect crop = _saveRoi & new CvRect(0, 0, imgToSave.Width, imgToSave.Height); using (Mat cropped = new Mat(imgToSave, crop)) using (Mat resized = new Mat()) { Cv2.Resize(cropped, resized, new CvSize(cropped.Width / 2, cropped.Height / 2)); var p = new ImageEncodingParam(ImwriteFlags.JpegQuality, 65); Cv2.ImWrite(path, resized, p); } } catch { } finally { if (imgToSave != null && !imgToSave.IsDisposed) imgToSave.Dispose(); } }); } catch { } }
        private void UpdateResultDisplay(int res, bool manual, double brightness = 0.0) { if (_lblBigResult == null || _lblBigResult.IsDisposed) return; _lblBigResult.Text = res == 1 ? "OK" : "NG"; _lblBigResult.BackColor = res == 1 ? Color.LimeGreen : Color.Red; if (!manual) { _totalCount++; if (res == 1) _okCount++; else _ngCount++; UpdateCounterDisplay(); AppendDailyLog(res, brightness); } }
        private void UpdateCounterDisplay() { if (_lblTotal == null || _lblTotal.IsDisposed) return; _lblTotal.Text = "総検査数 : " + _totalCount; _lblOk.Text = "良品 (OK): " + _okCount; _lblNg.Text = "不良 (NG): " + _ngCount; }

        private void UpdateSettingsFromUI()
        {
            if (_isLoadingConfig) return;

            // ★防弾：例外を握り潰し、描画ループを殺さない
            try
            {
                _triggerThreshold = (double)_nudTriggerThreshold.Value; _stabilityDurationMs = (int)_nudStabilityDuration.Value; _resetThreshold = (double)_nudResetThreshold.Value;
                _plcDelayMs = (int)_nudPlcDelayMs.Value; _maxRetryCount = (int)_nudRetryCount.Value; _retryDelayMs = (int)_nudRetryDelayMs.Value;
                _autoStartCount = (int)_nudAutoStartCount.Value; _roi = new CvRect((int)_nudRoiX.Value, (int)_nudRoiY.Value, (int)_nudRoiW.Value, (int)_nudRoiH.Value);
                _saveRoi = new CvRect((int)_nudSaveRoiX.Value, (int)_nudSaveRoiY.Value, (int)_nudSaveRoiW.Value, (int)_nudSaveRoiH.Value); _logKeepDays = (int)_nudLogKeepDays.Value;

                _measurement.WeldInspectRoi = new CvRect((int)_nudTiltLX.Value, (int)_nudTiltLY.Value, (int)_nudTiltLW.Value, (int)_nudTiltLH.Value);
                _measurement.WeldThreshValue = (int)_nudThreshOuterL.Value;
            }
            catch { }
        }

        private void LoadConfig()
        {
            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config.txt");
            if (!File.Exists(path)) return; _isLoadingConfig = true;
            try
            {
                var d = File.ReadAllLines(path).Select(l => l.Split('=')).Where(p => p.Length == 2).ToDictionary(p => p[0].Trim(), p => p[1].Trim());
                int GetI(string k, int def) => d.TryGetValue(k, out var v) && int.TryParse(v, out int i) ? i : def;
                double GetD(string k, double def) => d.TryGetValue(k, out var v) && double.TryParse(v, out double num) ? num : def;

                _triggerOnBright = d.TryGetValue("TriggerOnBright", out var tb) ? bool.Parse(tb) : true;
                _triggerThreshold = GetD("TriggerThreshold", _triggerThreshold);
                _stabilityDurationMs = GetI("StabilityDurationMs", _stabilityDurationMs);
                _plcDelayMs = GetI("PlcDelayMs", _plcDelayMs);
                _maxRetryCount = GetI("MaxRetryCount", _maxRetryCount);
                _retryDelayMs = GetI("RetryDelayMs", _retryDelayMs);
                _autoStartCount = GetI("AutoStartCount", _autoStartCount);
                _resetThreshold = GetD("ResetThreshold", _resetThreshold);
                _saveMode = GetI("SaveMode", _saveMode);
                _logKeepDays = GetI("LogKeepDays", _logKeepDays);

                _nudTiltLX.Value = Math.Max(_nudTiltLX.Minimum, Math.Min(_nudTiltLX.Maximum, GetI("TiltLX", _measurement.WeldInspectRoi.X)));
                _nudTiltLY.Value = Math.Max(_nudTiltLY.Minimum, Math.Min(_nudTiltLY.Maximum, GetI("TiltLY", _measurement.WeldInspectRoi.Y)));
                _nudTiltLW.Value = Math.Max(_nudTiltLW.Minimum, Math.Min(_nudTiltLW.Maximum, GetI("TiltLW", _measurement.WeldInspectRoi.Width)));
                _nudTiltLH.Value = Math.Max(_nudTiltLH.Minimum, Math.Min(_nudTiltLH.Maximum, GetI("TiltLH", _measurement.WeldInspectRoi.Height)));
                _nudThreshOuterL.Value = Math.Max(_nudThreshOuterL.Minimum, Math.Min(_nudThreshOuterL.Maximum, GetI("ThreshOuterL", _measurement.WeldThreshValue)));
            }
            catch { }
            finally { _isLoadingConfig = false; }
        }

        private void SaveConfig()
        {
            try
            {
                using (var sw = new StreamWriter(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config.txt")))
                {
                    sw.WriteLine("TriggerOnBright=" + _triggerOnBright); sw.WriteLine("TriggerThreshold=" + _triggerThreshold);
                    sw.WriteLine("StabilityDurationMs=" + _stabilityDurationMs); sw.WriteLine("PlcDelayMs=" + _plcDelayMs); sw.WriteLine("MaxRetryCount=" + _maxRetryCount); sw.WriteLine("RetryDelayMs=" + _retryDelayMs);
                    sw.WriteLine("AutoStartCount=" + _autoStartCount); sw.WriteLine("ResetThreshold=" + _resetThreshold); sw.WriteLine("SaveMode=" + _saveMode);

                    sw.WriteLine("TiltLX=" + _measurement.WeldInspectRoi.X);
                    sw.WriteLine("TiltLY=" + _measurement.WeldInspectRoi.Y);
                    sw.WriteLine("TiltLW=" + _measurement.WeldInspectRoi.Width);
                    sw.WriteLine("TiltLH=" + _measurement.WeldInspectRoi.Height);
                    sw.WriteLine("ThreshOuterL=" + _measurement.WeldThreshValue);
                }
            }
            catch { }
        }
    }
}