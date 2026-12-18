using System.Collections.Generic;
using Malang.Core;
using UnityEngine;

namespace Malang.Training
{
    /// <summary>경험치 목록의 한 줄 (Loc 키 + 점수).</summary>
    public struct XpRow
    {
        public string Key;
        public int Amount;

        public XpRow(string key, int amount)
        {
            Key = key;
            Amount = amount;
        }
    }

    /// <summary>
    /// 참여 경험치와 레벨 계산 (발표자료 16쪽: 점수가 아니라 참여로 경험치를 얻는다).
    /// - 단계를 끝까지 하면 단계마다 xpStageComplete (점수와 무관)
    /// - 세 단계를 모두 하면 xpDailyCourse
    /// - 세 단계 점수 합이 최고 기록보다 높으면 xpNewRecord
    /// </summary>
    public static class ProgressRules
    {
        public static readonly string[] StageXpKeys = { "done.xpS1", "done.xpS2", "done.xpS3" };

        public static int TotalScore(IReadOnlyList<StageResult> results)
        {
            int total = 0;
            for (int i = 0; i < results.Count; i++)
                total += Mathf.Max(0, results[i].score);
            return total;
        }

        public static bool CompletedCourse(IReadOnlyList<StageResult> results)
        {
            bool s1 = false, s2 = false, s3 = false;
            for (int i = 0; i < results.Count; i++)
            {
                s1 |= results[i].stage == 1;
                s2 |= results[i].stage == 2;
                s3 |= results[i].stage == 3;
            }

            return s1 && s2 && s3;
        }

        public static List<XpRow> XpRows(IReadOnlyList<StageResult> results, bool newRecord, GameConfig cfg)
        {
            var rows = new List<XpRow>();
            for (int stage = 1; stage <= 3; stage++)
            {
                for (int i = 0; i < results.Count; i++)
                {
                    if (results[i].stage == stage)
                    {
                        rows.Add(new XpRow(StageXpKeys[stage - 1], cfg.xpStageComplete));
                        break;
                    }
                }
            }

            if (CompletedCourse(results))
                rows.Add(new XpRow("done.xpCourse", cfg.xpDailyCourse));
            if (newRecord)
                rows.Add(new XpRow("done.xpRecord", cfg.xpNewRecord));
            return rows;
        }

        /// <summary>경험치를 더하고 레벨을 올린다. 반환값 = 오른 레벨 수.</summary>
        public static int AddXp(ref int level, ref int xp, int gain, GameConfig cfg)
        {
            int gained = 0;
            level = Mathf.Max(1, level);
            xp = Mathf.Max(0, xp) + Mathf.Max(0, gain);

            int need = cfg.XpNeededAt(level);
            while (need > 0 && xp >= need)
            {
                xp -= need;
                level++;
                gained++;
                need = cfg.XpNeededAt(level);
            }

            return gained;
        }

        /// <summary>새싹(캐릭터 성장) 단계: 0 없음, 1 새싹, 2 … (sproutLevel 마다 하나씩).</summary>
        public static int GrowthStage(int level, GameConfig cfg)
        {
            int every = Mathf.Max(1, cfg.sproutLevel);
            return Mathf.Max(0, level / every);
        }
    }

    /// <summary>
    /// 적응형 난이도 (발표자료 15쪽, 도전점 이론).
    /// 최근 diffRecentTrials 번 중 성공률 ≥ diffRaiseAt → 한 단계 어렵게(폭을 좁힘),
    /// &lt; diffLowerAt → 한 단계 쉽게(폭을 넓힘). 결과가 diffMinTrials 개 미만이면 그대로.
    /// 2단계 목표 구간 폭과 3단계 판정 창 모두 "좁을수록 어렵다".
    /// </summary>
    public static class AdaptiveDifficulty
    {
        public static float Next(float current, IList<int> recent, float step, float min, float max, GameConfig cfg)
        {
            float rate;
            if (!SuccessRate(recent, cfg, out rate))
                return current;

            float next = current;
            if (rate >= cfg.diffRaiseAt)
                next -= step;
            else if (rate < cfg.diffLowerAt)
                next += step;

            return Mathf.Clamp(next, min, max);
        }

        /// <summary>최근 결과의 성공률. 결과가 너무 적으면 false.</summary>
        public static bool SuccessRate(IList<int> recent, GameConfig cfg, out float rate)
        {
            rate = 0f;
            int window = Mathf.Max(1, cfg.diffRecentTrials);
            int count = recent == null ? 0 : Mathf.Min(window, recent.Count);
            if (count < Mathf.Max(1, cfg.diffMinTrials))
                return false;

            int successes = 0;
            for (int i = recent.Count - count; i < recent.Count; i++)
                successes += recent[i] > 0 ? 1 : 0;

            rate = (float)successes / count;
            return true;
        }

        /// <summary>새 결과를 붙이고 최근 window 개만 남긴다.</summary>
        public static void Append(List<int> recent, int[] outcomes, int window)
        {
            if (outcomes != null)
                recent.AddRange(outcomes);

            int keep = Mathf.Max(1, window);
            if (recent.Count > keep)
                recent.RemoveRange(0, recent.Count - keep);
        }
    }
}
