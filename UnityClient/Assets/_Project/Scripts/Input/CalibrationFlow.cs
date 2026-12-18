using System.Collections.Generic;
using Malang.Core;
using UnityEngine;

namespace Malang.Input
{
    public enum CalStep
    {
        Rest,        // 가볍게 잡고 힘 빼기 (calRestSeconds)
        GetReady,    // 최대 측정 직전 "준비…"
        Squeeze,     // 있는 힘껏 꾹 (calMaxWindowSeconds)
        Release,     // 측정 사이 힘 빼기
        Done,        // 성공: Rest·Max 확정
        Failed       // 범위가 너무 작음 → 다시
    }

    /// <summary>
    /// 개인 보정 흐름 (발표자료 Appendix G). 채널 합(필터 후)만 보고, 화면과 상관없이 Tick 으로 진행한다.
    /// 1. 휴식 2초 → 평균 = 휴식값. 표준편차가 크면(손이 움직임) 휴식 다시
    /// 2. 최대 3회: 준비 → 3초 동안 꾹(피크 기록) → 힘 빼기. 피크끼리 차이가 크면 1회 추가
    /// 3. 최대값 = 피크 대푯값. |최대 - 휴식| 이 최소 범위보다 작으면 실패(처음부터 다시)
    /// 눌렀을 때 값이 줄어드는 배선(최대 &lt; 휴식)도 휴식값에서 떨어진 크기로 같은 식으로 처리한다.
    /// </summary>
    public class CalibrationFlow
    {
        private readonly GameConfig cfg;
        private readonly float minRange;
        private readonly List<float> restSamples = new List<float>();
        private readonly List<float> peaks = new List<float>();

        private double stepStart;
        private float peak;
        private bool extraUsed;
        private int restRetries;

        public CalibrationFlow(GameConfig config, bool normalizedInput)
        {
            cfg = config;
            minRange = normalizedInput ? config.calMinRangeNormalized : config.calMinRange;
        }

        public CalStep Step { get; private set; }

        /// <summary>휴식을 다시 재는 중 (손이 움직였음).</summary>
        public bool RestRetried { get; private set; }

        /// <summary>휴식이 끝까지 흔들려서 재시도 한도 뒤 그대로 받아들였음 (센서 잡음이 큰 경우).</summary>
        public bool RestAcceptedUnstable { get; private set; }

        /// <summary>마지막 휴식 측정의 표준편차 (채널 합, 디버그·운영자 확인용).</summary>
        public float LastRestSd { get; private set; }

        public float Rest { get; private set; }
        public float Max { get; private set; }

        /// <summary>현재 몇 번째 최대 측정인지 (1부터).</summary>
        public int TrialNumber => Mathf.Min(peaks.Count + 1, TrialTotal);

        public int TrialTotal => Mathf.Max(1, cfg.calMaxTrials) + (extraUsed ? 1 : 0);

        public int CompletedTrials => peaks.Count;

        public IReadOnlyList<float> Peaks => peaks;

        /// <summary>지금 단계의 시간 진행률 0–1 (휴식·꾹 단계).</summary>
        public float StepProgress01 { get; private set; }

        /// <summary>
        /// 화면 캐릭터용 상대 힘 0–100: 휴식값에서 떨어진 크기 / (지금까지 피크 또는 최소 범위).
        /// </summary>
        public float LivePercent { get; private set; }

        public string FailReasonKey { get; private set; }

        public void Begin(double t)
        {
            restSamples.Clear();
            peaks.Clear();
            extraUsed = false;
            RestRetried = false;
            RestAcceptedUnstable = false;
            restRetries = 0;
            LastRestSd = 0f;
            Rest = 0f;
            Max = 0f;
            FailReasonKey = null;
            Enter(CalStep.Rest, t);
        }

        public void Tick(float sum, double t)
        {
            double elapsed = t - stepStart;
            UpdateLive(sum);

            switch (Step)
            {
                case CalStep.Rest:
                    restSamples.Add(sum);
                    StepProgress01 = Progress(elapsed, cfg.calRestSeconds);
                    if (elapsed >= cfg.calRestSeconds)
                        FinishRest(t);
                    break;

                case CalStep.GetReady:
                    StepProgress01 = 0f;
                    if (elapsed >= cfg.calGetReadySeconds)
                    {
                        peak = Rest;
                        Enter(CalStep.Squeeze, t);
                    }
                    break;

                case CalStep.Squeeze:
                    if (Mathf.Abs(sum - Rest) > Mathf.Abs(peak - Rest))
                        peak = sum;
                    StepProgress01 = Progress(elapsed, cfg.calMaxWindowSeconds);
                    if (elapsed >= cfg.calMaxWindowSeconds)
                        FinishSqueeze(t);
                    break;

                case CalStep.Release:
                    StepProgress01 = 0f;
                    float last = peaks[peaks.Count - 1];
                    bool relaxed = Mathf.Abs(sum - Rest) <= Mathf.Abs(last - Rest) * cfg.calReleaseFraction;
                    if (relaxed || elapsed >= cfg.calReleaseMaxWaitSeconds)
                        Enter(CalStep.GetReady, t);
                    break;
            }
        }

        private void FinishRest(double t)
        {
            float mean = 0f;
            for (int i = 0; i < restSamples.Count; i++)
                mean += restSamples[i];
            mean /= Mathf.Max(1, restSamples.Count);

            float variance = 0f;
            for (int i = 0; i < restSamples.Count; i++)
            {
                float d = restSamples[i] - mean;
                variance += d * d;
            }

            float sd = Mathf.Sqrt(variance / Mathf.Max(1, restSamples.Count));
            restSamples.Clear();
            LastRestSd = sd;

            // 모의 입력은 0–100 이라 원시값 기준 SD 를 비율로 줄여 쓴다.
            float limit = cfg.calRestStableSD * (minRange / Mathf.Max(1f, cfg.calMinRange));
            if (sd > limit)
            {
                if (restRetries < cfg.calRestMaxRetries)
                {
                    restRetries++;
                    RestRetried = true;
                    Enter(CalStep.Rest, t);
                    return;
                }

                // 센서 잡음 자체가 큰 경우: 끝없이 "가만히"를 반복하지 않고 평균으로 진행한다.
                // 쥐는 힘(최소 범위 이상)에 비하면 잡음은 작아서 0–100% 환산에는 문제가 없다.
                RestAcceptedUnstable = true;
            }

            Rest = mean;
            Enter(CalStep.GetReady, t);
        }

        private void FinishSqueeze(double t)
        {
            peaks.Add(peak);

            if (peaks.Count < TrialTotal)
            {
                Enter(CalStep.Release, t);
                return;
            }

            // 피크끼리 차이가 크면 1회 추가 (한 번만)
            if (!extraUsed && cfg.calMaxExtraTrials > 0 && PeaksDiffer())
            {
                extraUsed = true;
                Enter(CalStep.Release, t);
                return;
            }

            var deviations = new List<float>(peaks.Count);
            for (int i = 0; i < peaks.Count; i++)
                deviations.Add(Mathf.Abs(peaks[i] - Rest));
            float dev = Calibrator.Aggregate(deviations, cfg.calMaxAggregate);
            float sign = SignOfLargest();

            if (dev < minRange)
            {
                FailReasonKey = "cal.tooWeak";
                Enter(CalStep.Failed, t);
                return;
            }

            Max = Rest + sign * dev;
            Enter(CalStep.Done, t);
        }

        private bool PeaksDiffer()
        {
            float lo = float.MaxValue, hi = 0f;
            for (int i = 0; i < peaks.Count; i++)
            {
                float d = Mathf.Abs(peaks[i] - Rest);
                lo = Mathf.Min(lo, d);
                hi = Mathf.Max(hi, d);
            }

            return hi > 0f && (hi - lo) / hi > cfg.calMaxPeakDeviation;
        }

        private float SignOfLargest()
        {
            float best = 0f, sign = 1f;
            for (int i = 0; i < peaks.Count; i++)
            {
                float d = peaks[i] - Rest;
                if (Mathf.Abs(d) > best)
                {
                    best = Mathf.Abs(d);
                    sign = d >= 0f ? 1f : -1f;
                }
            }

            return sign;
        }

        private void UpdateLive(float sum)
        {
            if (Step == CalStep.Rest)
            {
                LivePercent = 0f;
                return;
            }

            float scale = minRange;
            for (int i = 0; i < peaks.Count; i++)
                scale = Mathf.Max(scale, Mathf.Abs(peaks[i] - Rest));
            if (Step == CalStep.Squeeze)
                scale = Mathf.Max(scale, Mathf.Abs(peak - Rest));

            LivePercent = Mathf.Clamp(Mathf.Abs(sum - Rest) / scale * 100f, 0f, 100f);
        }

        private void Enter(CalStep step, double t)
        {
            Step = step;
            stepStart = t;
            StepProgress01 = 0f;
        }

        private static float Progress(double elapsed, float duration)
        {
            return duration <= 0f ? 1f : Mathf.Clamp01((float)(elapsed / duration));
        }
    }
}
