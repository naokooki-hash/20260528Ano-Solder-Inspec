using System;
using System.Collections.Generic;
using System.Linq;
using OpenCvSharp;

using CvPoint = OpenCvSharp.Point;
using CvRect = OpenCvSharp.Rect;
using CvSize = OpenCvSharp.Size;

namespace _20260224SolderInspec
{
    public class HybridAIEngine
    {
        private double _learnedIdealArea = 0;
        private double _learnedIdealCircularity = 0;
        public bool IsTrained { get; private set; } = false;

        private List<double> _trainAreas = new List<double>();
        private List<double> _trainCircularities = new List<double>();

        public void TrainOkModel(Mat resizedGrayMat, int threshValue, CvRect roi)
        {
            ExtractFeatures(resizedGrayMat, threshValue, roi, out double area, out double circularity);
            if (area > 0)
            {
                _trainAreas.Add(area);
                _trainCircularities.Add(circularity);
                _learnedIdealArea = _trainAreas.Average();
                _learnedIdealCircularity = _trainCircularities.Average();
                IsTrained = true;
            }
        }

        public double PredictConfidence(Mat resizedGrayMat, int threshValue, CvRect roi)
        {
            if (!IsTrained) return 0.0;

            ExtractFeatures(resizedGrayMat, threshValue, roi, out double currentArea, out double currentCircularity);
            if (currentArea == 0) return 0.0;

            double areaScore = 100.0 - (Math.Abs(currentArea - _learnedIdealArea) / _learnedIdealArea * 100.0);
            double circScore = 100.0 - (Math.Abs(currentCircularity - _learnedIdealCircularity) / _learnedIdealCircularity * 100.0);

            double finalScore = (Math.Max(0, areaScore) + Math.Max(0, circScore)) / 2.0;
            return Math.Round(finalScore, 1);
        }

        private void ExtractFeatures(Mat mat, int threshValue, CvRect roi, out double bestArea, out double bestCircularity)
        {
            bestArea = 0;
            bestCircularity = 0;

            CvRect scaledRoi = new CvRect(roi.X / 4, roi.Y / 4, roi.Width / 4, roi.Height / 4);
            scaledRoi.Intersect(new CvRect(0, 0, mat.Width, mat.Height));
            if (scaledRoi.Width <= 0 || scaledRoi.Height <= 0) return;

            using (Mat roiMat = new Mat(mat, scaledRoi))
            using (Mat binMat = new Mat())
            {
                Cv2.Threshold(roiMat, binMat, threshValue, 255, ThresholdTypes.Binary);
                Cv2.FindContours(binMat, out OpenCvSharp.Point[][] contours, out HierarchyIndex[] hierarchy, RetrievalModes.External, ContourApproximationModes.ApproxSimple);

                foreach (var contour in contours)
                {
                    double area = Cv2.ContourArea(contour);
                    if (area < 10) continue;

                    double perimeter = Cv2.ArcLength(contour, true);
                    if (perimeter == 0) continue;

                    double circularity = (4 * Math.PI * area) / (perimeter * perimeter);

                    if (area > bestArea)
                    {
                        bestArea = area;
                        bestCircularity = circularity;
                    }
                }
            }
        }
    }

    public class MeasurementCore
    {
        public int WeldThreshValue { get; set; } = 120;
        public CvRect WeldInspectRoi { get; set; } = new CvRect(500, 500, 800, 800);
        public double CurrentConfidence { get; private set; } = 0.0;
        public HybridAIEngine AIEngine { get; } = new HybridAIEngine();

        // --- 互換性（ダミー）パラメータ ---
        public bool EnableJigCheck { get; set; } = true;
        public bool EnableOuterTiltCheck { get; set; } = true;
        public bool EnableHoleCheck { get; set; } = true;

        public int ThreshOuterL { get; set; } = 100;
        public int ThreshOuterR { get; set; } = 100;
        public int ThreshBtmInnerL { get; set; } = 51;
        public int ThreshBtmInnerR { get; set; } = 51;
        public int ThreshTopLeft { get; set; } = 12;
        public int ThreshTopRight { get; set; } = 12;
        public int ThreshBtmLeft { get; set; } = 51;
        public int ThreshBtmRight { get; set; } = 51;

        public int MinHoleArea { get; set; } = 100;
        public int MaxHoleArea { get; set; } = 10000;
        public double MinCircularity { get; set; } = 0.5;
        public int SplitBoundaryX { get; set; } = 320;
        public int SplitBoundaryY { get; set; } = 240;

        public double TargetOuterXOffsetMm { get; set; } = 0;
        public double OuterOffsetToleranceMm { get; set; } = 1;
        public double TargetOuterAngleDeg { get; set; } = 0;
        public double OuterAngleToleranceDeg { get; set; } = 1;
        public double TargetJigDistanceMm { get; set; } = 0;
        public double JigToleranceMm { get; set; } = 1;
        public double PixelToMmRatio { get; set; } = 0.1;
        public double TargetXOffsetMm { get; set; } = 0;
        public double OffsetToleranceMm { get; set; } = 1;
        public double TargetAngleDeg { get; set; } = 0;
        public double AngleToleranceDeg { get; set; } = 1;
        public double LastHoleDistancePx { get; set; } = 0;

        public CvRect TiltLeftRoi { get; set; } = new CvRect(0, 0, 100, 100);
        public CvRect TiltRightRoi { get; set; } = new CvRect(0, 0, 100, 100);
        public CvRect BtmMeasureRoi { get; set; } = new CvRect(0, 0, 100, 100);
        public CvRect BtmInnerLeftRoi { get; set; } = new CvRect(0, 0, 100, 100);
        public CvRect BtmInnerRightRoi { get; set; } = new CvRect(0, 0, 100, 100);
        public CvRect HolesRoi { get; set; } = new CvRect(0, 0, 100, 100);
        public CvRect JigLeftRoi { get; set; } = new CvRect(0, 0, 100, 100);
        public CvRect JigRightRoi { get; set; } = new CvRect(0, 0, 100, 100);

        private readonly object _imageLock = new object();
        private Mat _lastBinaryHole = new Mat();

        public void GetDebugImage(Mat dst)
        {
            lock (_imageLock)
            {
                if (_lastBinaryHole != null && !_lastBinaryHole.Empty())
                {
                    _lastBinaryHole.CopyTo(dst);
                }
            }
        }

        // =================================================================
        // ★修正点：常にAIの青枠（WeldInspectRoi）の中身だけをズームしてプレビューする
        // =================================================================
        public void UpdateDebugImageRealtime(Mat frame)
        {
            using (Mat gray = new Mat())
            {
                if (frame.Channels() == 3) Cv2.CvtColor(frame, gray, ColorConversionCodes.BGR2GRAY);
                else frame.CopyTo(gray);

                // 青枠の範囲だけを安全に切り抜く
                CvRect safeWeldRoi = WeldInspectRoi & new CvRect(0, 0, gray.Width, gray.Height);

                if (safeWeldRoi.Width > 0 && safeWeldRoi.Height > 0)
                {
                    using (Mat roiGray = new Mat(gray, safeWeldRoi))
                    using (Mat blurred = new Mat())
                    using (Mat binImg = new Mat())
                    {
                        Cv2.GaussianBlur(roiGray, blurred, new CvSize(5, 5), 0);
                        Cv2.Threshold(blurred, binImg, WeldThreshValue, 255, ThresholdTypes.Binary);

                        lock (_imageLock)
                        {
                            binImg.CopyTo(_lastBinaryHole);
                        }
                    }
                }
                else
                {
                    // 枠が画面外にはみ出した場合は真っ黒な画像を返す
                    lock (_imageLock)
                    {
                        using (Mat empty = new Mat(100, 100, MatType.CV_8UC1, new Scalar(0)))
                        {
                            empty.CopyTo(_lastBinaryHole);
                        }
                    }
                }
            }
        }

        public double CalculateBrightness(Mat frame, CvRect roi)
        {
            if (frame == null || frame.Empty()) return 0;
            CvRect safeRoi = roi & new CvRect(0, 0, frame.Width, frame.Height);
            if (safeRoi.Width <= 0 || safeRoi.Height <= 0) return 0;

            using (Mat roiMat = new Mat(frame, safeRoi))
            {
                return Cv2.Mean(roiMat)[0];
            }
        }

        public void DrawOverlay(Mat disp) { }

        public int Inspect(Mat frame, CvRect saveRoi, bool isDebug)
        {
            return CurrentConfidence >= 60.0 ? 1 : 2;
        }

        public void RunMeasurement(Mat colorMat, Mat grayMat, out Mat dispMat)
        {
            dispMat = new Mat();
            if (colorMat != null && !colorMat.Empty()) colorMat.CopyTo(dispMat);
            else Cv2.CvtColor(grayMat, dispMat, ColorConversionCodes.GRAY2BGR);

            using (Mat resizedGray = new Mat())
            {
                Cv2.Resize(grayMat, resizedGray, new CvSize(grayMat.Width / 4, grayMat.Height / 4));
                CurrentConfidence = AIEngine.PredictConfidence(resizedGray, WeldThreshValue, WeldInspectRoi);
            }

            // 青枠（検査エリア）の描画
            Cv2.Rectangle(dispMat, WeldInspectRoi, Scalar.Blue, 2);

            string aiText = $"AI Confidence: {CurrentConfidence:F1} %";
            Scalar textColor = CurrentConfidence >= 60.0 ? Scalar.LimeGreen : Scalar.Red;
            Cv2.PutText(dispMat, aiText, new CvPoint(WeldInspectRoi.X, WeldInspectRoi.Y - 10), HersheyFonts.HersheySimplex, 1.5, textColor, 3);

            if (AIEngine.IsTrained)
            {
                Cv2.PutText(dispMat, "AI: TRAINED", new CvPoint(30, 50), HersheyFonts.HersheySimplex, 1.5, Scalar.Orange, 3);
            }
            else
            {
                Cv2.PutText(dispMat, "AI: UNTRAINED", new CvPoint(30, 50), HersheyFonts.HersheySimplex, 1.5, Scalar.Gray, 3);
            }
        }
    }
}