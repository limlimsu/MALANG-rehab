using System;
using Malang.Core;

namespace Malang.Training
{
    /// <summary>훈련 단계 계약 (SPEC §4). 게임 규칙은 Tick 으로 받은 g 만 본다.</summary>
    public interface IStage
    {
        void Begin(StageConfig cfg);

        /// <summary>매 프레임. t = 세션 시작 후 초 (연결 끊김 일시정지 동안은 멈춘 시계).</summary>
        void Tick(float grip, double t);

        bool IsDone { get; }
        StageResult End();
    }

    /// <summary>
    /// 단계 시작 시 넘기는 설정. 기본값은 GameConfig.
    /// 코스 길이(시연용 짧은 코스)와 적응형 난이도가 일부 값을 덮어쓴다.
    /// 단계 규칙과 화면은 목표 개수·제한 시간·폭을 GameConfig 가 아니라 여기서 읽는다.
    /// </summary>
    public class StageConfig
    {
        public GameConfig Game;
        public float S2BandWidth;
        public float S3WindowMs;
        public int S1TargetKills;
        public float S1TimeLimitSeconds;
        public int S2LaunchTarget;
        public int S3NoteCount;
        public bool ShortCourse;

        /// <summary>전체 코스 + 기본 난이도.</summary>
        public static StageConfig FromDefaults(GameConfig game)
        {
            return new StageConfig
            {
                Game = game,
                S2BandWidth = game.s2BandWidth,
                S3WindowMs = game.s3WindowMs,
                S1TargetKills = game.s1TargetKills,
                S1TimeLimitSeconds = game.s1TimeLimitSeconds,
                S2LaunchTarget = game.s2LaunchTarget,
                S3NoteCount = game.s3NoteCount
            };
        }

        /// <summary>코스 길이와 현재 난이도(프로필 값)를 반영한 설정.</summary>
        public static StageConfig For(GameConfig game, bool shortCourse, float s2BandWidth, float s3WindowMs)
        {
            StageConfig cfg = FromDefaults(game);
            cfg.ShortCourse = shortCourse;
            if (s2BandWidth > 0f)
                cfg.S2BandWidth = s2BandWidth;
            if (s3WindowMs > 0f)
                cfg.S3WindowMs = s3WindowMs;

            if (shortCourse)
            {
                cfg.S1TargetKills = game.demoS1TargetKills;
                cfg.S1TimeLimitSeconds = game.demoS1TimeLimitSeconds;
                cfg.S2LaunchTarget = game.demoS2LaunchTarget;
                cfg.S3NoteCount = game.demoS3NoteCount;
            }

            return cfg;
        }
    }

    /// <summary>
    /// 단계 결과 + 지표 (SPEC §11, §12 sessions JSON 의 stages 항목).
    /// 해당 없는 지표는 -1.
    /// </summary>
    [Serializable]
    public class StageResult
    {
        public const float None = -1f;

        public int stage;
        public int tries;
        public int successes;
        /// <summary>아동 화면에 보이는 점수 (몬스터 수, 발사 수, 리듬 성공 수).</summary>
        public int score;

        // 1단계
        public float reactionMsMean = None;
        public int repetitions;

        // 2·3단계
        public float bandWidth = None;
        public float accuracyMae = None;
        public float holdSd = None;

        // 3단계
        public float windowMs = None;
        public float timingErrMs = None;

        /// <summary>시행별 성공(1)/실패(0), 순서대로. 2·3단계 적응형 난이도가 쓴다.</summary>
        public int[] outcomes = new int[0];
    }
}
