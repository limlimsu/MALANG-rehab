using System;
using System.Collections.Generic;
using System.IO;
using Malang.Core;
using Malang.Input;
using UnityEngine;

namespace Malang.Training
{
    /// <summary>
    /// 오늘의 세션: 세션 시계, 단계 결과, 힘 곡선(trace) 기록, 마무리(경험치·최고 기록·난이도·저장).
    /// 시계는 단계 화면이 진행 중일 때만 흐른다 (센서 연결 끊김 동안 멈춤).
    /// 흐름: Begin → (보정) → 단계마다 Record·AddResult → Complete (결과 화면) 또는 Abort (다음 체험자).
    /// </summary>
    public static class SessionManager
    {
        private static readonly List<StageResult> results = new List<StageResult>();
        private static readonly List<float> traceT = new List<float>();
        private static readonly List<float> traceG = new List<float>();
        private static readonly List<int> traceStage = new List<int>();
        private static readonly float[] stageStart = new float[3];
        private static int lastTracedStage;
        private static double lastTraceAt;
        private static DateTime startedAt;
        private static StageConfig stageConfig;

        public static bool IsActive { get; private set; }

        /// <summary>세션 시작 후 초 (일시정지 제외).</summary>
        public static double Time { get; private set; }

        public static IReadOnlyList<StageResult> Results => results;

        /// <summary>마지막으로 끝낸 세션 (결과·치료사 화면이 읽는다). 없으면 null.</summary>
        public static SessionSummary LastSummary { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            ClearSession();
            IsActive = false;
            LastSummary = null;
            stageConfig = null;
        }

        public static void Begin()
        {
            ClearSession();
            startedAt = DateTime.Now;
            IsActive = true;

            // 이번 세션 동안 쓰는 코스 길이·난이도를 고정한다.
            GameConfig cfg = GameConfig.Get();
            Profile p = ProgressStore.Current;
            stageConfig = StageConfig.For(cfg, DemoSettings.ShortCourse, p.s2BandWidth, p.s3WindowMs);
        }

        /// <summary>단계 화면이 쓰는 설정. 세션 밖(시연 중 바로 단계 화면을 연 경우)이면 지금 값으로 만든다.</summary>
        public static StageConfig StageConfigFor(GameConfig cfg)
        {
            if (IsActive && stageConfig != null)
                return stageConfig;

            Profile p = ProgressStore.Current;
            return StageConfig.For(cfg, DemoSettings.ShortCourse, p.s2BandWidth, p.s3WindowMs);
        }

        public static void Advance(float deltaTime)
        {
            Time += deltaTime;
        }

        /// <summary>매 프레임 호출. traceHz 간격으로 힘 곡선을 남긴다.</summary>
        public static void Record(int stage, float grip)
        {
            if (!IsActive)
                return;

            if (stage != lastTracedStage)
            {
                lastTracedStage = stage;
                if (stage >= 1 && stage <= 3)
                    stageStart[stage - 1] = (float)Time;
                lastTraceAt = double.NegativeInfinity;
            }

            double interval = 1d / Mathf.Max(1, GameConfig.Get().traceHz);
            if (Time - lastTraceAt < interval)
                return;

            lastTraceAt = Time;
            traceT.Add((float)Time);
            traceG.Add(grip);
            traceStage.Add(stage);
        }

        public static void AddResult(StageResult result)
        {
            if (result == null)
                return;

            results.Add(result);
            Debug.Log("[Session] stage " + result.stage + " 결과: " + JsonUtility.ToJson(result));
        }

        /// <summary>세션을 기록 없이 버린다 (다음 체험자, 중간 종료).</summary>
        public static void Abort()
        {
            ClearSession();
            IsActive = false;
        }

        public static void End()
        {
            IsActive = false;
        }

        /// <summary>
        /// 세션을 마친다: 경험치·레벨·최고 기록·난이도를 프로필에 반영하고 세션 JSON 을 저장한다.
        /// 결과 화면이 처음 열릴 때 한 번 부른다.
        /// </summary>
        public static SessionSummary Complete()
        {
            GameConfig cfg = GameConfig.Get();
            Profile p = ProgressStore.Current;
            var s = new SessionSummary
            {
                Results = new List<StageResult>(results),
                ShortCourse = stageConfig != null && stageConfig.ShortCourse,
                LevelBefore = p.level,
                XpBefore = p.xp,
                PreviousBest = p.bestTotal,
                S2WidthBefore = stageConfig != null ? stageConfig.S2BandWidth : cfg.s2BandWidth,
                S3WindowBefore = stageConfig != null ? stageConfig.S3WindowMs : cfg.s3WindowMs,
                TraceT = traceT.ToArray(),
                TraceG = traceG.ToArray(),
                TraceStage = traceStage.ToArray(),
                StageStart = (float[])stageStart.Clone(),
                Duration = (float)Time
            };

            s.TotalScore = ProgressRules.TotalScore(s.Results);
            s.NewRecord = ProgressRules.CompletedCourse(s.Results) && s.TotalScore > p.bestTotal;
            s.XpRows = ProgressRules.XpRows(s.Results, s.NewRecord, cfg);
            for (int i = 0; i < s.XpRows.Count; i++)
                s.XpGain += s.XpRows[i].Amount;

            int level = p.level;
            int xp = p.xp;
            s.LevelsGained = ProgressRules.AddXp(ref level, ref xp, s.XpGain, cfg);
            s.LevelAfter = level;
            s.XpAfter = xp;

            // 적응형 난이도: 이번 결과를 최근 기록에 붙이고 다음 세션 값을 정한다.
            for (int i = 0; i < s.Results.Count; i++)
            {
                if (s.Results[i].stage == 2)
                    AdaptiveDifficulty.Append(p.s2Recent, s.Results[i].outcomes, cfg.diffRecentTrials);
                else if (s.Results[i].stage == 3)
                    AdaptiveDifficulty.Append(p.s3Recent, s.Results[i].outcomes, cfg.diffRecentTrials);
            }

            s.S2WidthAfter = AdaptiveDifficulty.Next(s.S2WidthBefore, p.s2Recent, cfg.diffS2WidthStep,
                cfg.diffS2WidthMin, cfg.diffS2WidthMax, cfg);
            s.S3WindowAfter = AdaptiveDifficulty.Next(s.S3WindowBefore, p.s3Recent, cfg.diffS3WindowStepMs,
                cfg.diffS3WindowMinMs, cfg.diffS3WindowMaxMs, cfg);
            AdaptiveDifficulty.SuccessRate(p.s2Recent, cfg, out s.S2RecentRate);
            AdaptiveDifficulty.SuccessRate(p.s3Recent, cfg, out s.S3RecentRate);

            // 난이도가 바뀌면 최근 기록을 비워 새 난이도에서 다시 센다.
            if (!Mathf.Approximately(s.S2WidthAfter, s.S2WidthBefore))
                p.s2Recent.Clear();
            if (!Mathf.Approximately(s.S3WindowAfter, s.S3WindowBefore))
                p.s3Recent.Clear();

            // 보정값 (모의 입력이면 보정 없음)
            GripSource source = GripSource.Instance;
            if (source != null)
            {
                s.Device = source.Kind.ToString();
                s.CalibrationBypassed = source.Device != null && source.Device.IsNormalized &&
                                        cfg.mockBypassCalibration;
                s.CalRest = source.Calibration.Rest;
                s.CalMax = source.Calibration.Max;
                s.Calibrated = source.Calibration.IsReady && !s.CalibrationBypassed;
            }

            p.level = s.LevelAfter;
            p.xp = s.XpAfter;
            if (s.NewRecord)
                p.bestTotal = s.TotalScore;
            if (ProgressRules.CompletedCourse(s.Results))
                p.lastDoneDate = ProgressStore.Today;
            p.s2BandWidth = s.S2WidthAfter;
            p.s3WindowMs = s.S3WindowAfter;
            p.sessionCount++;
            s.SessionNumber = p.sessionCount;
            ProgressStore.Save();

            s.SavedPath = Save(s, p, cfg);
            LastSummary = s;
            IsActive = false;
            return s;
        }

        private static void ClearSession()
        {
            results.Clear();
            traceT.Clear();
            traceG.Clear();
            traceStage.Clear();
            for (int i = 0; i < stageStart.Length; i++)
                stageStart[i] = -1f;
            lastTracedStage = 0;
            lastTraceAt = double.NegativeInfinity;
            Time = 0d;
        }

        // ---------- 저장 (SPEC §12 sessions JSON, 서버 POST /sessions 로 보낼 형식) ----------

        public static string SessionsFolder => Path.Combine(Application.persistentDataPath, "sessions");

        private static string Save(SessionSummary s, Profile p, GameConfig cfg)
        {
            var record = new SessionRecord
            {
                childCode = p.childCode,
                startedAt = startedAt.ToString("o"),
                endedAt = DateTime.Now.ToString("o"),
                shortCourse = s.ShortCourse,
                device = s.Device,
                calibrated = s.Calibrated,
                calRest = s.CalRest,
                calMax = s.CalMax,
                stages = s.Results.ToArray(),
                totalScore = s.TotalScore,
                newRecord = s.NewRecord,
                xpGain = s.XpGain,
                levelBefore = s.LevelBefore,
                levelAfter = s.LevelAfter,
                s2BandWidthNext = s.S2WidthAfter,
                s3WindowMsNext = s.S3WindowAfter,
                traceHz = cfg.traceHz,
                traceT = s.TraceT,
                traceG = s.TraceG,
                traceStage = s.TraceStage
            };

            try
            {
                Directory.CreateDirectory(SessionsFolder);
                string path = Path.Combine(SessionsFolder, startedAt.ToString("yyyyMMdd_HHmmss") + ".json");
                File.WriteAllText(path, JsonUtility.ToJson(record));
                Debug.Log("[Session] 저장 → " + path);
                return path;
            }
            catch (Exception e)
            {
                Debug.LogError("[Session] 저장 실패 " + e.Message);
                return string.Empty;
            }
        }

        [Serializable]
        private class SessionRecord
        {
            public int schema = 1;
            public string childCode;
            public string startedAt;
            public string endedAt;
            public bool shortCourse;
            public string device;
            public bool calibrated;
            public float calRest;
            public float calMax;
            public StageResult[] stages;
            public int totalScore;
            public bool newRecord;
            public int xpGain;
            public int levelBefore;
            public int levelAfter;
            public float s2BandWidthNext;
            public float s3WindowMsNext;
            public int traceHz;
            public float[] traceT;
            public float[] traceG;
            public int[] traceStage;
        }
    }

    /// <summary>끝낸 세션 한 번의 요약. 결과 화면(아동)과 치료사 화면이 함께 쓴다.</summary>
    public class SessionSummary
    {
        public List<StageResult> Results;
        public bool ShortCourse;
        public int TotalScore;
        public int PreviousBest;
        public bool NewRecord;
        public List<XpRow> XpRows;
        public int XpGain;
        public int LevelBefore;
        public int XpBefore;
        public int LevelAfter;
        public int XpAfter;
        public int LevelsGained;

        public float S2WidthBefore;
        public float S2WidthAfter;
        public float S3WindowBefore;
        public float S3WindowAfter;
        public float S2RecentRate;
        public float S3RecentRate;

        public string Device;
        public bool Calibrated;
        public bool CalibrationBypassed;
        public float CalRest;
        public float CalMax;

        public float[] TraceT;
        public float[] TraceG;
        public int[] TraceStage;
        /// <summary>단계별 시작 시각(세션 시계, 초). 안 한 단계는 -1.</summary>
        public float[] StageStart;
        public float Duration;

        public int SessionNumber;
        public string SavedPath;

        public StageResult Stage(int stage)
        {
            if (Results == null)
                return null;
            for (int i = 0; i < Results.Count; i++)
            {
                if (Results[i].stage == stage)
                    return Results[i];
            }

            return null;
        }

        public int ScoreOf(int stage)
        {
            StageResult r = Stage(stage);
            return r != null ? r.score : 0;
        }
    }
}
