using Malang.Core;
using Malang.Training;
using UnityEngine;
using UnityEngine.UI;

namespace Malang.UI
{
    /// <summary>
    /// 메인 화면: 레벨·경험치, 자물쇠(보호자 모드), 캐릭터와 말풍선, 시작 버튼.
    /// 진행 기록(ProgressStore)을 보여 준다. 레벨이 sproutLevel 이상이면 머리에 새싹.
    /// 오늘의 코스를 마쳤으면 졸린 말랑이 + "오늘 재활 완료! 내일 또 만나" (버튼은 눌러도 시작하지 않음).
    /// 부스 시연: 다음 체험자는 F3 / 치료사 화면의 "다음 체험자" / 보호자 모드의 시연용 초기화로 되돌린다.
    /// </summary>
    public class MainScreen : ScreenBase
    {
        [SerializeField] private Button startButton;
        [SerializeField] private LocText startLabel;
        [SerializeField] private LongPressButton lockButton;
        [SerializeField] private GuardianPanel guardian;
        [SerializeField] private LocText levelNumber;
        [SerializeField] private RectTransform xpFill;
        [SerializeField] private LocText toNextText;
        [SerializeField] private LocText bubbleText;
        [SerializeField] private CharacterView character;

        private bool doneToday;

        public override ScreenId Id => ScreenId.Main;

        private void Awake()
        {
            if (startButton != null)
                startButton.onClick.AddListener(OnStart);
            if (lockButton != null)
                lockButton.LongPressed += OnLockHeld;
        }

        private void OnDestroy()
        {
            if (startButton != null)
                startButton.onClick.RemoveListener(OnStart);
            if (lockButton != null)
                lockButton.LongPressed -= OnLockHeld;
        }

        public override void OnEnter()
        {
            ProgressStore.Changed += Refresh;
            Refresh();
        }

        public override void OnExit()
        {
            ProgressStore.Changed -= Refresh;
            if (guardian != null)
                guardian.Close();
        }

        private void Refresh()
        {
            Profile p = ProgressStore.Current;
            ShowProgress(p.level, p.xp);

            doneToday = ProgressStore.TodayDone;
            if (character != null)
            {
                character.SetSleepy(doneToday);
                character.SetSprout(ProgressRules.GrowthStage(p.level, Config) > 0);
            }

            if (bubbleText != null)
                bubbleText.Key = doneToday ? "main.sleepy" : "main.greet";
            if (startLabel != null)
                startLabel.Key = doneToday ? "main.doneBtn" : "main.start";
        }

        private void ShowProgress(int level, int xp)
        {
            int need = Config.XpNeededAt(level);

            if (levelNumber != null)
                levelNumber.SetRaw(level.ToString());

            if (xpFill != null)
            {
                Vector2 max = xpFill.anchorMax;
                max.x = need > 0 ? Mathf.Clamp01((float)xp / need) : 0f;
                xpFill.anchorMax = max;
            }

            if (toNextText != null)
                toNextText.SetArgs(Mathf.Max(0, need - xp));
        }

        private void OnStart()
        {
            if (doneToday)
                return; // 오늘은 끝. 시연에서는 F3 / 다음 체험자로 초기화

            SessionManager.Begin();
            Go(CalibrationScreen.Needed(Config) ? ScreenId.Calibration : ScreenId.Stage1);
        }

        private void OnLockHeld()
        {
            if (guardian != null)
                guardian.Open();
        }
    }
}
