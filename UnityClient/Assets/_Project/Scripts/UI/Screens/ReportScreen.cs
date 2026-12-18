using System.Collections.Generic;
using System.Globalization;
using Malang.Core;
using Malang.Training;
using UnityEngine;
using UnityEngine.UI;

namespace Malang.UI
{
    /// <summary>
    /// 치료사·보호자 화면 (어른용, 발표자료 15·17·19쪽을 실제 세션 데이터로).
    /// - 방금 한 세션의 힘 곡선 (단계별 배경, 쥐기 50% / 놓기 20% 기준선)
    /// - 다섯 지표: 힘 정확도 · 유지 안정성 · 반복 횟수 · 반응 시간 · 타이밍 오차
    /// - 보정값, 다음 세션 난이도(적응형), 저장된 기록
    /// - "다음 체험자": 시연용 프로필로 되돌리고 메인으로 (부스 시연)
    /// </summary>
    public class ReportScreen : ScreenBase
    {
        [SerializeField] private LocText metaText;
        [SerializeField] private LineGraph curve;
        [SerializeField] private RectTransform[] stageBands = new RectTransform[3];
        [SerializeField] private LocText[] metricValues = new LocText[5];
        [SerializeField] private LocText calibrationText;
        [SerializeField] private LocText difficultyS2Text;
        [SerializeField] private LocText difficultyS3Text;
        [SerializeField] private LocText savedText;
        [SerializeField] private LocText durationText;
        [SerializeField] private Button nextVisitorButton;
        [SerializeField] private Button backButton;

        private readonly List<Vector2> points = new List<Vector2>();

        public override ScreenId Id => ScreenId.Report;

        private static CultureInfo Inv => CultureInfo.InvariantCulture;

        private void Awake()
        {
            nextVisitorButton.onClick.AddListener(OnNextVisitor);
            backButton.onClick.AddListener(OnBack);
        }

        private void OnDestroy()
        {
            nextVisitorButton.onClick.RemoveListener(OnNextVisitor);
            backButton.onClick.RemoveListener(OnBack);
        }

        public override void OnEnter()
        {
            SessionSummary s = SessionManager.LastSummary;
            if (s == null)
            {
                Go(ScreenId.Main);
                return;
            }

            Profile p = ProgressStore.Current;
            metaText.SetArgs(p.childCode, s.LevelAfter,
                Loc.T(s.ShortCourse ? "report.courseShort" : "report.courseFull"), Duration(s.Duration));

            ShowCurve(s);
            ShowMetrics(s);
            ShowFooter(s);
        }

        // ---------- 힘 곡선 ----------

        private void ShowCurve(SessionSummary s)
        {
            points.Clear();
            float[] t = s.TraceT;
            float[] g = s.TraceG;
            float end = Mathf.Max(1f, s.Duration);
            if (t != null && t.Length > 0)
                end = Mathf.Max(end, t[t.Length - 1]);

            if (t != null && g != null)
            {
                for (int i = 0; i < t.Length && i < g.Length; i++)
                    points.Add(new Vector2(t[i] / end, Mathf.Clamp01(g[i] / 100f)));
            }

            curve.SetPoints(points);

            // 단계 배경: 시작 시각 ~ 다음 단계 시작(또는 끝)
            for (int i = 0; i < stageBands.Length; i++)
            {
                RectTransform band = stageBands[i];
                if (band == null)
                    continue;

                float from = s.StageStart != null && i < s.StageStart.Length ? s.StageStart[i] : -1f;
                band.gameObject.SetActive(from >= 0f);
                if (from < 0f)
                    continue;

                float to = end;
                for (int j = i + 1; j < s.StageStart.Length; j++)
                {
                    if (s.StageStart[j] >= 0f)
                    {
                        to = s.StageStart[j];
                        break;
                    }
                }

                band.anchorMin = new Vector2(from / end, 0f);
                band.anchorMax = new Vector2(to / end, 1f);
                band.offsetMin = Vector2.zero;
                band.offsetMax = Vector2.zero;
            }
        }

        // ---------- 지표 ----------

        private void ShowMetrics(SessionSummary s)
        {
            StageResult s1 = s.Stage(1);
            StageResult s2 = s.Stage(2);
            StageResult s3 = s.Stage(3);

            // 힘 정확도: 2·3단계 평균 오차 (있는 것만)
            float acc = MeanOf(s2 != null ? s2.accuracyMae : StageResult.None,
                s3 != null ? s3.accuracyMae : StageResult.None);

            SetValue(0, acc, "report.unitPp", "0.0");
            SetValue(1, s2 != null ? s2.holdSd : StageResult.None, "report.unitPp", "0.0");
            SetValue(2, s1 != null ? s1.repetitions : StageResult.None, "report.unitTimes", "0");
            SetValue(3, s1 != null ? s1.reactionMsMean : StageResult.None, "report.unitMs", "0");
            SetValue(4, s3 != null ? s3.timingErrMs : StageResult.None, "report.unitMs", "0");
        }

        private void SetValue(int index, float value, string unitKey, string format)
        {
            LocText label = index < metricValues.Length ? metricValues[index] : null;
            if (label == null)
                return;

            if (value < 0f)
                label.SetRaw("—");
            else
                label.SetArgsKey(unitKey, value.ToString(format, Inv));
        }

        private static float MeanOf(float a, float b)
        {
            if (a >= 0f && b >= 0f)
                return (a + b) * 0.5f;
            return a >= 0f ? a : b;
        }

        // ---------- 아래 정보 ----------

        private void ShowFooter(SessionSummary s)
        {
            if (s.CalibrationBypassed || !s.Calibrated)
                calibrationText.Set(s.CalibrationBypassed ? "report.calMock" : "report.calNone", null);
            else
                calibrationText.SetArgsKey("report.cal", s.CalRest.ToString("0", Inv), s.CalMax.ToString("0", Inv));

            difficultyS2Text.SetArgsKey("report.diffS2", s.S2WidthBefore.ToString("0.#", Inv),
                s.S2WidthAfter.ToString("0.#", Inv), Percent(s.S2RecentRate), Trend(s.S2WidthBefore, s.S2WidthAfter));
            difficultyS3Text.SetArgsKey("report.diffS3", s.S3WindowBefore.ToString("0", Inv),
                s.S3WindowAfter.ToString("0", Inv), Percent(s.S3RecentRate), Trend(s.S3WindowBefore, s.S3WindowAfter));

            if (string.IsNullOrEmpty(s.SavedPath))
                savedText.Set("report.notSaved", null);
            else
                savedText.SetArgsKey("report.saved", s.SessionNumber, System.IO.Path.GetFileName(s.SavedPath));

            if (durationText != null)
                durationText.SetArgsKey("report.points", s.TraceT != null ? s.TraceT.Length : 0,
                    Config.traceHz);
        }

        private static string Percent(float rate)
        {
            return Mathf.RoundToInt(rate * 100f) + "%";
        }

        private static string Trend(float before, float after)
        {
            if (after < before - 0.01f)
                return Loc.T("report.harder");
            if (after > before + 0.01f)
                return Loc.T("report.easier");
            return Loc.T("report.same");
        }

        private static string Duration(float seconds)
        {
            int total = Mathf.Max(0, Mathf.RoundToInt(seconds));
            return (total / 60) + ":" + (total % 60).ToString("00");
        }

        private void OnNextVisitor()
        {
            if (AppManager.Instance != null)
                AppManager.Instance.NextVisitor();
            else
                Go(ScreenId.Main);
        }

        private void OnBack()
        {
            Go(ScreenId.Result);
        }
    }
}
