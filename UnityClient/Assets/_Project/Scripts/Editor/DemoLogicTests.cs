using System;
using System.Collections.Generic;
using Malang.Core;
using Malang.Input;
using Malang.Training;
#if !MALANG_OFFLINE_TEST
using UnityEditor;
#endif
using UnityEngine;

namespace Malang.EditorTools
{
    /// <summary>
    /// MALANG > Self Test > Demo Logic : 부스 시연용으로 추가한 규칙 확인 (Play 없이, Console 에 PASS/FAIL).
    /// 시연 코스 길이, 시행별 결과 기록, 경험치·레벨, 적응형 난이도, 보정 흐름.
    /// MALANG_OFFLINE_TEST 를 정의하면 Unity 없이(.NET 콘솔) 같은 검사를 돌릴 수 있다.
    /// </summary>
    public static class DemoLogicTests
    {
        private const float Dt = 1f / 60f;

        private static int passed;
        private static int failed;

        public static Action<string> Log = Debug.Log;
        public static Action<string> LogError = Debug.LogError;

#if !MALANG_OFFLINE_TEST
        [MenuItem("MALANG/Self Test/Demo Logic", priority = 61)]
#endif
        public static void Run()
        {
            RunAll();
        }

        /// <summary>반환값 = 실패 수.</summary>
        public static int RunAll()
        {
            passed = 0;
            failed = 0;

            DemoCourse_Config();
            DemoCourse_Stage2Outcomes();
            DemoCourse_Stage3Outcomes();
            Xp_DemoProfileLevelsUp();
            Xp_MultiLevel();
            Xp_Rows();
            Difficulty_Rules();
            Difficulty_Window();
            Calibration_Normal();
            Calibration_ReversedWiring();
            Calibration_TooWeak();
            Calibration_RestMoves();
            Calibration_ExtraTrial();
            Calibration_WaitsForRelease();

            string summary = "[SelfTest] 시연 규칙: " + passed + " 통과, " + failed + " 실패";
            if (failed == 0)
                Log(summary);
            else
                LogError(summary);
            return failed;
        }

        // ---------- 시연 코스 ----------

        private static void DemoCourse_Config()
        {
            GameConfig g = NewConfig();
            StageConfig full = StageConfig.FromDefaults(g);
            StageConfig demo = StageConfig.For(g, true, 15f, 175f);
            Check("코스: 전체 코스는 GameConfig 값 그대로",
                full.S1TargetKills == g.s1TargetKills && full.S2LaunchTarget == g.s2LaunchTarget &&
                full.S3NoteCount == g.s3NoteCount && full.S2BandWidth == g.s2BandWidth);
            Check("코스: 시연 코스는 몬스터 5 · 로켓 2 · 노트 6",
                demo.S1TargetKills == g.demoS1TargetKills && demo.S2LaunchTarget == g.demoS2LaunchTarget &&
                demo.S3NoteCount == g.demoS3NoteCount && demo.S1TimeLimitSeconds == g.demoS1TimeLimitSeconds);
            Check("코스: 프로필 난이도(폭 15, 창 175)가 반영됨", demo.S2BandWidth == 15f && demo.S3WindowMs == 175f);
            Check("코스: 난이도 0 이면 기본값", StageConfig.For(g, false, 0f, 0f).S2BandWidth == g.s2BandWidth);
        }

        private static void DemoCourse_Stage2Outcomes()
        {
            GameConfig g = NewConfig();
            StageConfig cfg = StageConfig.For(g, true, 0f, 0f);
            var stage = new Stage2Charge();
            stage.Begin(cfg);
            double t = 0d;

            // 1회: 시간 초과(실패) → 힘 빼기 → 2·3회: 구간 안에서 버티기 성공
            t = Feed(stage, t, 0f, g.s2TrialTimeLimitSeconds + 0.5f);
            for (int i = 0; i < cfg.S2LaunchTarget; i++)
            {
                t = Feed(stage, t, g.s2BandCenter, g.s2HoldSeconds + 0.2f);
                t = Feed(stage, t, g.s2BandCenter, g.s2LaunchSequenceSeconds + 0.1f);
                t = Feed(stage, t, 0f, 0.3f);
            }

            StageResult r = stage.End();
            Check("2단계 시연: 로켓 2번이면 끝", stage.IsDone && stage.Launches == cfg.S2LaunchTarget);
            Check("2단계: 시행별 결과 [0,1,1]", Same(r.outcomes, 0, 1, 1));
        }

        private static void DemoCourse_Stage3Outcomes()
        {
            GameConfig g = NewConfig();
            StageConfig cfg = StageConfig.For(g, true, 0f, 0f);
            var stage = new Stage3Rhythm();
            stage.Begin(cfg);

            // 아무것도 안 하면 노트마다 "늦었어"
            double t = 0d;
            double end = stage.HoldEndOf(cfg.S3NoteCount - 1) + 3d;
            while (t < end && !stage.IsDone)
            {
                stage.Tick(0f, t);
                t += Dt;
            }

            StageResult r = stage.End();
            bool allZero = r.outcomes.Length == cfg.S3NoteCount;
            for (int i = 0; i < r.outcomes.Length; i++)
                allZero &= r.outcomes[i] == 0;
            Check("3단계 시연: 노트 6개 판정 후 끝", stage.IsDone && stage.JudgedCount == cfg.S3NoteCount);
            Check("3단계: 노트마다 결과 기록 (모두 0)", allZero);
        }

        // ---------- 경험치·레벨 ----------

        private static void Xp_DemoProfileLevelsUp()
        {
            GameConfig g = NewConfig();
            int level = g.demoLevel, xp = g.demoXp;
            int gain = 3 * g.xpStageComplete + g.xpDailyCourse; // 기록 없이 코스 완료
            int up = ProgressRules.AddXp(ref level, ref xp, gain, g);
            Check("경험치: 시연 프로필(Lv4 · 90)은 코스 한 번으로 Lv5", up == 1 && level == 5 &&
                                                              xp == g.demoXp + gain - g.XpNeededAt(4));
            Check("성장: Lv5 부터 새싹", ProgressRules.GrowthStage(5, g) == 1 && ProgressRules.GrowthStage(4, g) == 0);
        }

        private static void Xp_MultiLevel()
        {
            GameConfig g = NewConfig();
            int level = 1, xp = 0;
            int up = ProgressRules.AddXp(ref level, ref xp, g.xpPerLevelLow * 2 + 10, g);
            Check("경험치: 두 레벨 한꺼번에", up == 2 && level == 3 && xp == 10);
        }

        private static void Xp_Rows()
        {
            GameConfig g = NewConfig();
            var results = new List<StageResult>
            {
                new StageResult { stage = 1, score = 5 },
                new StageResult { stage = 2, score = 2 },
                new StageResult { stage = 3, score = 4 }
            };
            List<XpRow> rows = ProgressRules.XpRows(results, true, g);
            int sum = 0;
            for (int i = 0; i < rows.Count; i++)
                sum += rows[i].Amount;
            Check("경험치 목록: 단계 3 + 코스 + 새 기록 = 5줄", rows.Count == 5 && rows[3].Key == "done.xpCourse" &&
                                                     rows[4].Key == "done.xpRecord");
            Check("경험치 합: 30×3 + 50 + 20 = 160",
                sum == 3 * g.xpStageComplete + g.xpDailyCourse + g.xpNewRecord);
            Check("점수 합 11, 코스 완료", ProgressRules.TotalScore(results) == 11 && ProgressRules.CompletedCourse(results));

            results.RemoveAt(2);
            Check("중간에 그만두면 코스 경험치 없음", ProgressRules.XpRows(results, false, g).Count == 2 &&
                                            !ProgressRules.CompletedCourse(results));
        }

        // ---------- 적응형 난이도 ----------

        private static void Difficulty_Rules()
        {
            GameConfig g = NewConfig();
            Func<int[], float> next = o => AdaptiveDifficulty.Next(20f, new List<int>(o), g.diffS2WidthStep,
                g.diffS2WidthMin, g.diffS2WidthMax, g);

            Check("난이도: 성공 2/2 (≥80%) → 폭 20 → 15", Mathf.Approximately(next(new[] { 1, 1 }), 15f));
            Check("난이도: 성공 1/3 (<50%) → 폭 20 → 25", Mathf.Approximately(next(new[] { 1, 0, 0 }), 25f));
            Check("난이도: 성공 3/5 (60%) → 그대로", Mathf.Approximately(next(new[] { 1, 1, 1, 0, 0 }), 20f));
            Check("난이도: 결과 1개뿐 → 그대로", Mathf.Approximately(next(new[] { 1 }), 20f));
            Check("난이도: 최솟값 아래로 안 내려감",
                Mathf.Approximately(AdaptiveDifficulty.Next(g.diffS2WidthMin, new List<int> { 1, 1, 1 },
                    g.diffS2WidthStep, g.diffS2WidthMin, g.diffS2WidthMax, g), g.diffS2WidthMin));
            Check("난이도: 3단계 판정 창 200 → 175 ms",
                Mathf.Approximately(AdaptiveDifficulty.Next(200f, new List<int> { 1, 1, 1, 1 }, g.diffS3WindowStepMs,
                    g.diffS3WindowMinMs, g.diffS3WindowMaxMs, g), 175f));
        }

        private static void Difficulty_Window()
        {
            GameConfig g = NewConfig();
            var recent = new List<int> { 0, 0, 0, 0 };
            AdaptiveDifficulty.Append(recent, new[] { 1, 1, 1, 1, 1 }, g.diffRecentTrials);
            float rate;
            AdaptiveDifficulty.SuccessRate(recent, g, out rate);
            Check("난이도: 최근 5개만 본다 (오래된 실패는 버림)", recent.Count == g.diffRecentTrials && Mathf.Approximately(rate, 1f));
        }

        // ---------- 보정 흐름 ----------

        private static CalibrationFlow RunCalibration(GameConfig g, float rest, float squeeze, float noise,
            float[] perTrial = null)
        {
            var flow = new CalibrationFlow(g, false);
            double t = 0d;
            flow.Begin(t);
            var rng = new System.Random(7);
            int guard = 0;

            while (flow.Step != CalStep.Done && flow.Step != CalStep.Failed && guard++ < 60 * 60)
            {
                float value = rest;
                if (flow.Step == CalStep.Squeeze)
                {
                    int k = flow.CompletedTrials;
                    float target = perTrial != null && k < perTrial.Length ? perTrial[k] : squeeze;
                    // 쥐는 동안 피크까지 올라갔다가 살짝 내려옴
                    value = Mathf.Lerp(rest, target, Mathf.Clamp01(flow.StepProgress01 * 3f));
                }

                value += (float)(rng.NextDouble() * 2d - 1d) * noise;
                flow.Tick(value, t);
                t += Dt;
            }

            return flow;
        }

        private static void Calibration_Normal()
        {
            GameConfig g = NewConfig();
            CalibrationFlow f = RunCalibration(g, 500f, 2500f, 10f);
            Check("보정: 휴식 500 · 최대 2500 → 성공", f.Step == CalStep.Done &&
                                              Mathf.Abs(f.Rest - 500f) < 15f && Mathf.Abs(f.Max - 2500f) < 25f);
            Check("보정: 최대 측정 3회", f.CompletedTrials == g.calMaxTrials);
        }

        private static void Calibration_ReversedWiring()
        {
            GameConfig g = NewConfig();
            CalibrationFlow f = RunCalibration(g, 3000f, 1000f, 10f);
            var cal = new Calibrator();
            cal.SetRest(f.Rest);
            cal.SetMax(f.Max);
            Check("보정: 누르면 값이 줄어드는 배선도 성공 (최대 < 휴식)", f.Step == CalStep.Done && f.Max < f.Rest);
            Check("보정: 그 배선에서 중간 힘 = 약 50%", Mathf.Abs(cal.Normalize(2000f) - 50f) < 2f);
        }

        private static void Calibration_TooWeak()
        {
            GameConfig g = NewConfig();
            CalibrationFlow f = RunCalibration(g, 500f, 500f + g.calMinRange * 0.5f, 5f);
            Check("보정: 범위가 너무 작으면 실패(다시)", f.Step == CalStep.Failed && f.FailReasonKey == "cal.tooWeak");
        }

        private static void Calibration_RestMoves()
        {
            GameConfig g = NewConfig();
            var flow = new CalibrationFlow(g, false);
            double t = 0d;
            flow.Begin(t);
            // 2초 동안 크게 흔들림 → 휴식 다시
            for (int i = 0; t <= g.calRestSeconds + Dt; i++)
            {
                flow.Tick(i % 2 == 0 ? 400f : 700f, t);
                t += Dt;
            }

            Check("보정: 휴식 중 손이 움직이면 휴식 다시", flow.Step == CalStep.Rest && flow.RestRetried);

            // 계속 흔들리면(센서 잡음이 큰 경우) 재시도 한도 뒤에는 평균으로 넘어간다
            for (int i = 0; t <= (g.calRestMaxRetries + 1) * g.calRestSeconds + 2 * Dt; i++)
            {
                if (flow.Step != CalStep.Rest)
                    break;
                flow.Tick(i % 2 == 0 ? 400f : 700f, t);
                t += Dt;
            }

            Check("보정: 휴식이 끝까지 흔들려도 무한 반복하지 않음",
                flow.Step == CalStep.GetReady && flow.RestAcceptedUnstable && Mathf.Abs(flow.Rest - 550f) < 20f);
        }

        private static void Calibration_ExtraTrial()
        {
            GameConfig g = NewConfig();
            CalibrationFlow f = RunCalibration(g, 500f, 2500f, 5f, new[] { 2500f, 1500f, 2400f, 2450f });
            Check("보정: 피크 차이가 크면 1회 추가 (총 4회)", f.Step == CalStep.Done && f.CompletedTrials == 4);
            Check("보정: 최대 = 가장 센 피크", Mathf.Abs(f.Max - 2500f) < 20f);
        }

        private static void Calibration_WaitsForRelease()
        {
            GameConfig g = NewConfig();
            var flow = new CalibrationFlow(g, false);
            double t = 0d;
            flow.Begin(t);
            t = FeedCal(flow, t, 500f, g.calRestSeconds + 0.05f);
            t = FeedCal(flow, t, 500f, g.calGetReadySeconds + 0.05f);
            t = FeedCal(flow, t, 2500f, g.calMaxWindowSeconds + 0.05f);
            bool releasing = flow.Step == CalStep.Release;
            t = FeedCal(flow, t, 2500f, g.calReleaseMaxWaitSeconds * 0.5f); // 계속 쥐고 있음
            bool stillWaiting = flow.Step == CalStep.Release;
            FeedCal(flow, t, 520f, 0.1f);
            Check("보정: 측정 사이엔 힘을 뺄 때까지 기다린다", releasing && stillWaiting && flow.Step == CalStep.GetReady);
        }

        // ---------- 도우미 ----------

        private static GameConfig NewConfig()
        {
#if MALANG_OFFLINE_TEST
            return new GameConfig();
#else
            return ScriptableObject.CreateInstance<GameConfig>(); // 코드 기본값 (에셋 수정과 무관하게)
#endif
        }

        private static double Feed(StageBase stage, double t, float g, float seconds)
        {
            double end = t + seconds;
            while (t < end)
            {
                stage.Tick(g, t);
                t += Dt;
            }

            return t;
        }

        private static double FeedCal(CalibrationFlow flow, double t, float sum, float seconds)
        {
            double end = t + seconds;
            while (t < end)
            {
                flow.Tick(sum, t);
                t += Dt;
            }

            return t;
        }

        private static bool Same(int[] actual, params int[] expected)
        {
            if (actual == null || actual.Length != expected.Length)
                return false;
            for (int i = 0; i < expected.Length; i++)
            {
                if (actual[i] != expected[i])
                    return false;
            }

            return true;
        }

        private static void Check(string name, bool ok)
        {
            if (ok)
            {
                passed++;
                Log("[SelfTest] PASS  " + name);
            }
            else
            {
                failed++;
                LogError("[SelfTest] FAIL  " + name);
            }
        }
    }
}
