using System;
using System.Collections.Generic;
using System.Linq;
using OpenCvSharp;

using CvPoint = OpenCvSharp.Point;
using CvRect = OpenCvSharp.Rect;
using CvSize = OpenCvSharp.Size;

namespace _20260224SolderInspec
{
    // =================================================================
    // 【複数パターン対応】 グレースケール・パターン認識エンジン
    // =================================================================
    public class HybridAIEngine
    {
        // 複数のテンプレートを保持するリスト
        private List<Mat> _templates = new List<Mat>();

        public bool IsTrained => _templates.Count > 0;
        public int TrainedCount => _templates.Count;

        public void TrainOkModel(Mat resizedGrayMat, int threshValue, CvRect roi)
        {
            CvRect scaledRoi = new CvRect(roi.X / 4, roi.Y / 4, roi.Width / 4, roi.Height / 4);
            scaledRoi.Intersect(new CvRect(0, 0, resizedGrayMat.Width, resizedGrayMat.Height));
            if (scaledRoi.Width <= 0 || scaledRoi.Height <= 0) return;

            int tWidth = Math.Max(2, scaledRoi.Width / 2);
            int tHeight = Math.Max(2, scaledRoi.Height / 2);
            int tX = scaledRoi.X + (scaledRoi.Width - tWidth) / 2;
            int tY = scaledRoi.Y + (scaledRoi.Height - tHeight) / 2;
            CvRect templateRoi = new CvRect(tX, tY, tWidth, tHeight);

            // リストに新しいパターンをどんどん追加する
            _templates.Add(new Mat(resizedGrayMat, templateRoi).Clone());

            // ※最大登録数を20個に制限（メモリ保護のため、古いものから消す）
            if (_templates.Count > 20)
            {
                if (_templates[0] != null) _templates[0].Dispose();
                _templates.RemoveAt(0);
            }
        }

        // 登録されたパターンをすべてリセットする関数（アプリ再起動でも消えます）
        public void ClearModels()
        {
            foreach (var t in _templates) if (t != null && !t.IsDisposed) t.Dispose();
            _templates.Clear();
        }

        public double PredictConfidence(Mat resizedGrayMat, int threshValue, CvRect roi)
        {
            if (!IsTrained) return 0.0;

            CvRect scaledRoi = new CvRect(roi.X / 4, roi.Y / 4, roi.Width / 4, roi.Height / 4);
            scaledRoi.Intersect(new CvRect(0, 0, resizedGrayMat.Width, resizedGrayMat.Height));

            double maxScore = 0.0;

            using (Mat searchArea = new Mat(resizedGrayMat, scaledRoi))
            {
                // 登録されている全パターンと総当たりでマッチングし、最高のスコアを採用
                foreach (var template in _templates)
                {
                    if (scaledRoi.Width < template.Width || scaledRoi.Height < template.Height) continue;

                    using (Mat result = new Mat())
                    {
                        Cv2.MatchTemplate(searchArea, template, result, TemplateMatchModes.CCoeffNormed);
                        Cv2.MinMaxLoc(result, out double minVal, out double maxVal, out CvPoint minLoc, out CvPoint maxLoc);

                        double score = Math.Max(0, maxVal) * 100.0;
                        if (score > maxScore) maxScore = score;
                    }
                }
            }
            return Math.Round(maxScore, 1);
        }
    }

    // =================================================================
    // メイン測定クラス
    // =================================================================
    public class MeasurementCore
    {
        public int WeldThreshValue { get; set; } = 120;
        public CvRect WeldInspectRoi { get; set; } = new CvRect(500, 500, 800, 800);
        public double CurrentConfidence { get; private set; } = 0.0;
        public HybridAIEngine AIEngine { get; } = new HybridAIEngine();

        // --- 互換性パラメータ ---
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
            return CurrentConfidence >= 60.0 ? 1 : 2;
        }

        public void RunMeasurement(Mat colorMat, Mat grayMat, out Mat dummyDisp)
        {
            dummyDisp = new Mat();
            using (Mat resizedGray = new Mat())
            {
                Cv2.Resize(grayMat, resizedGray, new CvSize(grayMat.Width / 4, grayMat.Height / 4));
                CurrentConfidence = AIEngine.PredictConfidence(resizedGray, WeldThreshValue, WeldInspectRoi);
            }
        }

        public void DrawOverlay(Mat disp)
        {
            Cv2.Rectangle(disp, WeldInspectRoi, Scalar.Blue, 2);
            string aiText = $"AI Confidence: {CurrentConfidence:F1} %";
            Scalar textColor = CurrentConfidence >= 60.0 ? Scalar.LimeGreen : Scalar.Red;
            Cv2.PutText(disp, aiText, new CvPoint(WeldInspectRoi.X, WeldInspectRoi.Y - 10), HersheyFonts.HersheySimplex, 1.5, textColor, 3);

            // ★画面に「何パターンの良品を学習しているか」を表示
            if (AIEngine.IsTrained) Cv2.PutText(disp, $"AI: TRAINED ({AIEngine.TrainedCount} ptn)", new CvPoint(30, 50), HersheyFonts.HersheySimplex, 1.5, Scalar.Orange, 3);
            else Cv2.PutText(disp, "AI: UNTRAINED", new CvPoint(30, 50), HersheyFonts.HersheySimplex, 1.5, Scalar.Gray, 3);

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