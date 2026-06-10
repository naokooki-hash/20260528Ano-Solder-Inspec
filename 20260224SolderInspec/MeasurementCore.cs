using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using OpenCvSharp;

using CvPoint = OpenCvSharp.Point;
using CvRect = OpenCvSharp.Rect;
using CvSize = OpenCvSharp.Size;

namespace _20260224SolderInspec
{
    // =================================================================
    // 【OK/NG アンサンブル対応】 グレースケール・パターン認識エンジン
    // =================================================================
    public class HybridAIEngine
    {
        private List<Mat> _okTemplates = new List<Mat>();
        private List<Mat> _ngTemplates = new List<Mat>();

        public bool IsTrained => _okTemplates.Count > 0 || _ngTemplates.Count > 0;
        public int OkTrainedCount => _okTemplates.Count;
        public int NgTrainedCount => _ngTemplates.Count;

        // ★ 良品(OK)を覚える
        public void TrainOkModel(Mat resizedGrayMat, int threshValue, CvRect roi)
        {
            Mat t = ExtractTemplate(resizedGrayMat, roi);
            if (t != null)
            {
                _okTemplates.Add(t);
                if (_okTemplates.Count > 20) { _okTemplates[0].Dispose(); _okTemplates.RemoveAt(0); }
            }
        }

        // ★ 不良品(NG)を覚える
        public void TrainNgModel(Mat resizedGrayMat, int threshValue, CvRect roi)
        {
            Mat t = ExtractTemplate(resizedGrayMat, roi);
            if (t != null)
            {
                _ngTemplates.Add(t);
                if (_ngTemplates.Count > 20) { _ngTemplates[0].Dispose(); _ngTemplates.RemoveAt(0); }
            }
        }

        private Mat ExtractTemplate(Mat img, CvRect roi)
        {
            CvRect scaledRoi = new CvRect(roi.X / 4, roi.Y / 4, roi.Width / 4, roi.Height / 4);
            scaledRoi.Intersect(new CvRect(0, 0, img.Width, img.Height));
            if (scaledRoi.Width <= 0 || scaledRoi.Height <= 0) return null;

            int tWidth = Math.Max(2, scaledRoi.Width / 2);
            int tHeight = Math.Max(2, scaledRoi.Height / 2);
            int tX = scaledRoi.X + (scaledRoi.Width - tWidth) / 2;
            int tY = scaledRoi.Y + (scaledRoi.Height - tHeight) / 2;
            return new Mat(img, new CvRect(tX, tY, tWidth, tHeight)).Clone();
        }

        public void SaveModels(string folderPath)
        {
            if (!Directory.Exists(folderPath)) Directory.CreateDirectory(folderPath);
            foreach (var file in Directory.GetFiles(folderPath, "*.png")) File.Delete(file);
            for (int i = 0; i < _okTemplates.Count; i++)
                if (_okTemplates[i] != null && !_okTemplates[i].IsDisposed)
                    Cv2.ImWrite(Path.Combine(folderPath, $"ok_{i}.png"), _okTemplates[i]);
            for (int i = 0; i < _ngTemplates.Count; i++)
                if (_ngTemplates[i] != null && !_ngTemplates[i].IsDisposed)
                    Cv2.ImWrite(Path.Combine(folderPath, $"ng_{i}.png"), _ngTemplates[i]);
        }

        public void ClearModels()
        {
            foreach (var t in _okTemplates) if (t != null && !t.IsDisposed) t.Dispose();
            foreach (var t in _ngTemplates) if (t != null && !t.IsDisposed) t.Dispose();
            _okTemplates.Clear();
            _ngTemplates.Clear();
        }

        public void LoadModels(string folderPath)
        {
            ClearModels();
            if (!Directory.Exists(folderPath)) return;
            var files = Directory.GetFiles(folderPath, "*.png");
            foreach (var file in files)
            {
                Mat mat = Cv2.ImRead(file, ImreadModes.Grayscale);
                if (!mat.Empty())
                {
                    string fileName = Path.GetFileName(file);
                    if (fileName.StartsWith("ok_")) _okTemplates.Add(mat);
                    else if (fileName.StartsWith("ng_")) _ngTemplates.Add(mat);
                }
            }
        }

        // ★ OKスコアとNGスコアの両方を同時に計算して出力する
        public void PredictConfidence(Mat resizedGrayMat, CvRect roi, out double okScore, out double ngScore)
        {
            okScore = 0.0; ngScore = 0.0;
            if (!IsTrained) return;

            CvRect scaledRoi = new CvRect(roi.X / 4, roi.Y / 4, roi.Width / 4, roi.Height / 4);
            scaledRoi.Intersect(new CvRect(0, 0, resizedGrayMat.Width, resizedGrayMat.Height));

            using (Mat searchArea = new Mat(resizedGrayMat, scaledRoi))
            {
                foreach (var template in _okTemplates)
                {
                    if (scaledRoi.Width < template.Width || scaledRoi.Height < template.Height) continue;
                    using (Mat result = new Mat())
                    {
                        Cv2.MatchTemplate(searchArea, template, result, TemplateMatchModes.CCoeffNormed);
                        Cv2.MinMaxLoc(result, out double minVal, out double maxVal, out CvPoint minLoc, out CvPoint maxLoc);
                        double score = Math.Max(0, maxVal) * 100.0;
                        if (score > okScore) okScore = score;
                    }
                }
                foreach (var template in _ngTemplates)
                {
                    if (scaledRoi.Width < template.Width || scaledRoi.Height < template.Height) continue;
                    using (Mat result = new Mat())
                    {
                        Cv2.MatchTemplate(searchArea, template, result, TemplateMatchModes.CCoeffNormed);
                        Cv2.MinMaxLoc(result, out double minVal, out double maxVal, out CvPoint minLoc, out CvPoint maxLoc);
                        double score = Math.Max(0, maxVal) * 100.0;
                        if (score > ngScore) ngScore = score;
                    }
                }
            }
            okScore = Math.Round(okScore, 1);
            ngScore = Math.Round(ngScore, 1);
        }
    }

    // =================================================================
    // メイン測定クラス
    // =================================================================
    public class MeasurementCore
    {
        public int WeldThreshValue { get; set; } = 120;
        public CvRect WeldInspectRoi { get; set; } = new CvRect(500, 500, 800, 800);

        public double CurrentConfidence { get; private set; } = 0.0; // OKのスコア
        public double CurrentNgConfidence { get; private set; } = 0.0; // NGのスコア
        public double PassScoreThreshold { get; set; } = 70.0; // 画面から渡される合格ライン

        public HybridAIEngine AIEngine { get; } = new HybridAIEngine();

        public bool EnableJigCheck { get; set; } = true;
        public bool EnableOuterTiltCheck { get; set; } = true;
        public bool EnableHoleCheck { get; set; } = true;
        public int ThreshOuterL { get; set; } = 100; public int ThreshOuterR { get; set; } = 100;
        public int ThreshBtmInnerL { get; set; } = 51; public int ThreshBtmInnerR { get; set; } = 51;
        public int ThreshTopLeft { get; set; } = 12; public int ThreshTopRight { get; set; } = 12;
        public int ThreshBtmLeft { get; set; } = 51; public int ThreshBtmRight { get; set; } = 51;
        public int MinHoleArea { get; set; } = 100; public int MaxHoleArea { get; set; } = 10000; public double MinCircularity { get; set; } = 0.5;
        public int SplitBoundaryX { get; set; } = 320; public int SplitBoundaryY { get; set; } = 240;
        public double TargetOuterXOffsetMm { get; set; } = 0; public double OuterOffsetToleranceMm { get; set; } = 1;
        public double TargetOuterAngleDeg { get; set; } = 0; public double OuterAngleToleranceDeg { get; set; } = 1;
        public double TargetJigDistanceMm { get; set; } = 0; public double JigToleranceMm { get; set; } = 1;
        public double PixelToMmRatio { get; set; } = 0.1;
        public double TargetXOffsetMm { get; set; } = 0; public double OffsetToleranceMm { get; set; } = 1;
        public double TargetAngleDeg { get; set; } = 0; public double AngleToleranceDeg { get; set; } = 1;
        public double LastHoleDistancePx { get; set; } = 0;

        public CvRect TiltLeftRoi { get; set; } = new CvRect(0, 0, 100, 100); public CvRect TiltRightRoi { get; set; } = new CvRect(0, 0, 100, 100);
        public CvRect BtmMeasureRoi { get; set; } = new CvRect(0, 0, 100, 100);
        public CvRect BtmInnerLeftRoi { get; set; } = new CvRect(0, 0, 100, 100); public CvRect BtmInnerRightRoi { get; set; } = new CvRect(0, 0, 100, 100);
        public CvRect HolesRoi { get; set; } = new CvRect(0, 0, 100, 100);
        public CvRect JigLeftRoi { get; set; } = new CvRect(0, 0, 100, 100); public CvRect JigRightRoi { get; set; } = new CvRect(0, 0, 100, 100);

        private readonly object _imageLock = new object();
        private Mat _lastBinaryHole = new Mat();

        public void GetDebugImage(Mat dst)
        {
            lock (_imageLock) { if (_lastBinaryHole != null && !_lastBinaryHole.Empty()) _lastBinaryHole.CopyTo(dst); }
        }

        public void UpdateDebugImageRealtime(Mat frame)
        {
            using (Mat gray = new Mat())
            {
                if (frame.Channels() == 3) Cv2.CvtColor(frame, gray, ColorConversionCodes.BGR2GRAY); else frame.CopyTo(gray);
                using (Mat blurred = new Mat()) using (Mat binFull = new Mat())
                {
                    Cv2.GaussianBlur(gray, blurred, new CvSize(5, 5), 0);
                    Cv2.Threshold(blurred, binFull, WeldThreshValue, 255, ThresholdTypes.Binary);
                    CvRect safeWeldRoi = WeldInspectRoi & new CvRect(0, 0, binFull.Width, binFull.Height);
                    if (safeWeldRoi.Width > 0 && safeWeldRoi.Height > 0) Cv2.Rectangle(binFull, safeWeldRoi, new Scalar(128), 5);
                    lock (_imageLock) { binFull.CopyTo(_lastBinaryHole); }
                }
            }
        }

        public double CalculateBrightness(Mat frame, CvRect roi)
        {
            if (frame == null || frame.Empty()) return 0;
            CvRect safeRoi = roi & new CvRect(0, 0, frame.Width, frame.Height);
            if (safeRoi.Width <= 0 || safeRoi.Height <= 0) return 0;
            using (Mat roiMat = new Mat(frame, safeRoi)) return Cv2.Mean(roiMat)[0];
        }

        public int Inspect(Mat frame, CvRect saveRoi, bool isDebug)
        {
            // ★ 手動テスト時の合否判定も相対評価にする
            if (CurrentConfidence >= PassScoreThreshold && CurrentConfidence > CurrentNgConfidence) return 1;
            return 2;
        }

        public void RunMeasurement(Mat colorMat, Mat grayMat, out Mat dummyDisp)
        {
            dummyDisp = new Mat();
            using (Mat resizedGray = new Mat())
            {
                Cv2.Resize(grayMat, resizedGray, new CvSize(grayMat.Width / 4, grayMat.Height / 4));
                // OKとNGのスコアを同時に算出
                AIEngine.PredictConfidence(resizedGray, WeldInspectRoi, out double okScore, out double ngScore);
                CurrentConfidence = okScore;
                CurrentNgConfidence = ngScore;
            }
        }

        public void DrawOverlay(Mat disp)
        {
            Cv2.Rectangle(disp, WeldInspectRoi, Scalar.Blue, 2);

            // ★ OK/NG の状態に応じた文字色（OKスコアが閾値以上 ＆ OKスコアのほうがNGより高いか）
            bool isPass = (CurrentConfidence >= PassScoreThreshold && CurrentConfidence > CurrentNgConfidence);
            Scalar textColor = isPass ? Scalar.LimeGreen : Scalar.Red;

            // 画面に「OKスコア」と「NGスコア（登録があれば）」を描画
            string scoreText = $"OK: {CurrentConfidence:F1} %";
            if (AIEngine.NgTrainedCount > 0) scoreText += $" / NG: {CurrentNgConfidence:F1} %";

            Cv2.PutText(disp, scoreText, new CvPoint(WeldInspectRoi.X, WeldInspectRoi.Y - 10), HersheyFonts.HersheySimplex, 1.2, textColor, 3);

            // 学習パターンの数を表示
            string statusText = "AI: UNTRAINED";
            if (AIEngine.IsTrained) statusText = $"AI: TRAINED (OK:{AIEngine.OkTrainedCount} NG:{AIEngine.NgTrainedCount})";
            Cv2.PutText(disp, statusText, new CvPoint(30, 50), HersheyFonts.HersheySimplex, 1.2, Scalar.Orange, 3);

            if (EnableOuterTiltCheck) { Cv2.Rectangle(disp, TiltLeftRoi, Scalar.Cyan, 1); Cv2.Rectangle(disp, TiltRightRoi, Scalar.Cyan, 1); }
            if (EnableHoleCheck) { Cv2.Rectangle(disp, HolesRoi, Scalar.Orange, 1); }
            if (EnableJigCheck) { Cv2.Rectangle(disp, JigLeftRoi, Scalar.Yellow, 1); Cv2.Rectangle(disp, JigRightRoi, Scalar.Yellow, 1); }
            Cv2.Rectangle(disp, BtmMeasureRoi, new Scalar(0, 150, 150), 1);
            Cv2.Rectangle(disp, BtmInnerLeftRoi, new Scalar(0, 0, 255), 1); Cv2.Rectangle(disp, BtmInnerRightRoi, new Scalar(0, 0, 255), 1);
            Cv2.Line(disp, new CvPoint(0, SplitBoundaryY), new CvPoint(disp.Width, SplitBoundaryY), Scalar.LightGray, 1);
            Cv2.Line(disp, new CvPoint(SplitBoundaryX, 0), new CvPoint(SplitBoundaryX, disp.Height), Scalar.LightGray, 1);
        }
    }
}