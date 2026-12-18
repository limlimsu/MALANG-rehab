using System.Collections;
using Malang.Audio;
using Malang.Core;
using Malang.Training;
using UnityEngine;
using UnityEngine.UI;

namespace Malang.UI
{
    /// <summary>
    /// 결과 화면 (아동용, 발표자료 16쪽).
    /// - 오늘 한 것 3칸: 몬스터 · 로켓 · 리듬 (점수만, 임상 수치는 보여 주지 않음) + 새 기록 표시
    /// - 경험치 목록이 한 줄씩 나타나며 경험치 바가 찬다. 레벨이 오르면 배너 + 새싹이 돋는다.
    /// - "메인으로", 어른용 "치료사 화면 보기"
    /// 세션은 이 화면이 처음 열릴 때 마무리된다 (SessionManager.Complete). 치료사 화면에서 돌아오면 다시 계산하지 않는다.
    /// </summary>
    public class ResultScreen : ScreenBase
    {
        private const float RowPopSeconds = 0.25f;
        private const float BarSecondsPerFill = 0.6f;

        [SerializeField] private Button homeButton;
        [SerializeField] private Button reportButton;
        [SerializeField] private LocText[] statValues = new LocText[3];
        [SerializeField] private GameObject newRecordBadge;
        [SerializeField] private GameObject[] rows = new GameObject[0];
        [SerializeField] private LocText[] rowLabels = new LocText[0];
        [SerializeField] private LocText[] rowAmounts = new LocText[0];
        [SerializeField] private LocText levelNumber;
        [SerializeField] private RectTransform xpFill;
        [SerializeField] private LocText toNextText;
        [SerializeField] private GameObject levelUpBanner;
        [SerializeField] private LocText levelUpText;
        [SerializeField] private CharacterView character;
        [SerializeField] private AudioSource sfx;

        private SessionSummary summary;
        private Coroutine revealRoutine;
        private AudioClip rowClip;
        private AudioClip levelClip;
        private int shownLevel;

        public override ScreenId Id => ScreenId.Result;

        private void Awake()
        {
            if (homeButton != null)
                homeButton.onClick.AddListener(OnHome);
            if (reportButton != null)
                reportButton.onClick.AddListener(OnReport);
        }

        private void OnDestroy()
        {
            if (homeButton != null)
                homeButton.onClick.RemoveListener(OnHome);
            if (reportButton != null)
                reportButton.onClick.RemoveListener(OnReport);
        }

        public override void OnEnter()
        {
            bool fresh = SessionManager.IsActive;
            summary = fresh ? SessionManager.Complete() : SessionManager.LastSummary;
            if (summary == null)
            {
                Go(ScreenId.Main);
                return;
            }

            for (int i = 0; i < statValues.Length; i++)
            {
                if (statValues[i] != null)
                    statValues[i].SetRaw(IntStrings.Get(summary.ScoreOf(i + 1)));
            }

            if (newRecordBadge != null)
                newRecordBadge.SetActive(summary.NewRecord);

            for (int i = 0; i < rows.Length; i++)
            {
                bool has = i < summary.XpRows.Count;
                if (has)
                {
                    rowLabels[i].Key = summary.XpRows[i].Key;
                    rowAmounts[i].SetRaw("+" + summary.XpRows[i].Amount);
                }

                rows[i].SetActive(has && !fresh);
                rows[i].transform.localScale = Vector3.one;
            }

            if (fresh)
            {
                // 처음 열림: 이전 상태에서 시작해 한 줄씩 올린다.
                ShowLevel(summary.LevelBefore, summary.XpBefore);
                SetBanner(false, summary.LevelBefore);
                character.SetSprout(ProgressRules.GrowthStage(summary.LevelBefore, Config) > 0);
                revealRoutine = StartCoroutine(Reveal());
            }
            else
            {
                ShowLevel(summary.LevelAfter, summary.XpAfter);
                SetBanner(summary.LevelsGained > 0, summary.LevelAfter);
                character.SetSprout(ProgressRules.GrowthStage(summary.LevelAfter, Config) > 0);
            }

            character.SetSleepy(false);
        }

        public override void OnExit()
        {
            if (revealRoutine != null)
                StopCoroutine(revealRoutine);
            revealRoutine = null;
        }

        private IEnumerator Reveal()
        {
            int level = summary.LevelBefore;
            int xp = summary.XpBefore;
            float interval = Mathf.Max(0.05f, Config.xpRevealIntervalSeconds);

            yield return new WaitForSeconds(interval);

            for (int i = 0; i < summary.XpRows.Count && i < rows.Length; i++)
            {
                rows[i].SetActive(true);
                Play(RowClip());
                yield return PopRow(rows[i].transform);

                int remaining = summary.XpRows[i].Amount;
                while (remaining > 0)
                {
                    int need = Mathf.Max(1, Config.XpNeededAt(level));
                    int add = Mathf.Min(remaining, need - xp);
                    yield return FillBar(level, xp, xp + add, need);
                    xp += add;
                    remaining -= add;

                    if (xp >= need)
                    {
                        bool grows = ProgressRules.GrowthStage(level + 1, Config) >
                                     ProgressRules.GrowthStage(level, Config);
                        level++;
                        xp = 0;
                        ShowLevel(level, xp);
                        SetBanner(true, level);
                        Play(LevelClip());
                        if (grows)
                            character.PopSprout();
                    }
                }

                yield return new WaitForSeconds(interval);
            }

            ShowLevel(summary.LevelAfter, summary.XpAfter);
            revealRoutine = null;
        }

        private IEnumerator PopRow(Transform row)
        {
            for (float t = 0f; t < RowPopSeconds; t += Time.deltaTime)
            {
                float k = t / RowPopSeconds;
                float s = k < 0.7f ? Mathf.Lerp(0.7f, 1.06f, k / 0.7f) : Mathf.Lerp(1.06f, 1f, (k - 0.7f) / 0.3f);
                row.localScale = new Vector3(s, s, 1f);
                yield return null;
            }

            row.localScale = Vector3.one;
        }

        private IEnumerator FillBar(int level, int from, int to, int need)
        {
            float duration = BarSecondsPerFill * Mathf.Clamp01((float)(to - from) / need) + 0.1f;
            for (float t = 0f; t < duration; t += Time.deltaTime)
            {
                float v = Mathf.Lerp(from, to, t / duration);
                SetFill(v / need);
                yield return null;
            }

            ShowLevel(level, to);
        }

        private void ShowLevel(int level, int xp)
        {
            if (level != shownLevel && levelNumber != null)
                levelNumber.SetRaw(level.ToString());
            shownLevel = level;

            int need = Config.XpNeededAt(level);
            SetFill(need > 0 ? (float)xp / need : 0f);
            if (toNextText != null)
                toNextText.SetArgs(Mathf.Max(0, need - xp));
        }

        private void SetFill(float fraction)
        {
            if (xpFill == null)
                return;
            Vector2 max = xpFill.anchorMax;
            max.x = Mathf.Clamp01(fraction);
            xpFill.anchorMax = max;
        }

        private void SetBanner(bool visible, int level)
        {
            if (levelUpBanner != null)
                levelUpBanner.SetActive(visible);
            if (visible && levelUpText != null)
                levelUpText.SetArgs(level);
        }

        private void Play(AudioClip clip)
        {
            if (sfx != null && clip != null && AudioPrefs.SoundEnabled)
                sfx.PlayOneShot(clip);
        }

        private AudioClip RowClip()
        {
            if (rowClip == null)
                rowClip = ProceduralAudio.Tick();
            return rowClip;
        }

        private AudioClip LevelClip()
        {
            if (levelClip == null)
                levelClip = ProceduralAudio.Good();
            return levelClip;
        }

        private void OnHome()
        {
            Go(ScreenId.Main);
        }

        private void OnReport()
        {
            Go(ScreenId.Report);
        }
    }
}
