using Malang.Core;
using Malang.Input;
using Malang.Training;
using UnityEngine;
using UnityEngine.UI;

namespace Malang.UI
{
    /// <summary>
    /// 개인 보정 화면 ("말랑이 맞추기", 발표자료 10쪽·Appendix G).
    /// 휴식 2초 → 최대 3회 → 범위 확인을 CalibrationFlow 로 진행하고, 성공하면 바로 1단계로 넘어간다.
    /// 캐릭터는 지금까지 잰 범위 기준으로 눌려서 "내 힘에 맞춰진다"는 걸 보여 준다.
    /// 모의 입력(보정 우회)이면 흐름은 그대로 보여 주되 값은 저장하지 않는다.
    /// 운영자용 "건너뛰기": 이미 보정값이 있거나 모의 입력일 때만 보인다.
    /// </summary>
    public class CalibrationScreen : ScreenBase
    {
        private const int MaxDots = 4;

        [SerializeField] private Button skipButton;
        [SerializeField] private LocText instruction;
        [SerializeField] private LocText subText;
        [SerializeField] private RectTransform progressFill;
        [SerializeField] private GameObject progressRoot;
        [SerializeField] private Image[] trialDots = new Image[0];
        [SerializeField] private CharacterView character;

        private CalibrationFlow flow;
        private GripSource source;
        private bool bypass;
        private double clock;
        private double holdUntil;
        private CalStep shownStep = (CalStep)(-1);
        private int shownTrial = -1;
        private bool shownRetry;
        private bool finished;

        public override ScreenId Id => ScreenId.Calibration;

        private void Awake()
        {
            if (skipButton != null)
                skipButton.onClick.AddListener(Continue);
        }

        private void OnDestroy()
        {
            if (skipButton != null)
                skipButton.onClick.RemoveListener(Continue);
        }

        public override void OnEnter()
        {
            source = GripSource.Instance;
            IGripDevice device = source != null ? source.Device : null;
            bool normalized = device != null && device.IsNormalized;
            bypass = normalized && Config.mockBypassCalibration;

            flow = new CalibrationFlow(Config, normalized);
            clock = 0d;
            finished = false;
            shownStep = (CalStep)(-1);
            shownTrial = -1;
            flow.Begin(clock);

            if (character != null)
                character.FollowGrip = false;
            if (skipButton != null)
                skipButton.gameObject.SetActive(bypass || (source != null && source.Calibration.IsReady));

            Refresh();
        }

        public override void OnExit()
        {
            if (character != null)
            {
                character.Apply(0f);
                character.FollowGrip = true;
            }
        }

        /// <summary>보정이 필요한지: 매 세션 보정이 켜져 있거나, 센서인데 보정값이 없을 때.</summary>
        public static bool Needed(GameConfig config)
        {
            GripSource src = GripSource.Instance;
            if (src == null || src.Device == null)
                return false;
            if (config.calibrateEachSession)
                return true;

            bool bypassed = src.Device.IsNormalized && config.mockBypassCalibration;
            return !bypassed && !src.Calibration.IsReady;
        }

        private void Update()
        {
            if (flow == null || finished || source == null)
                return;

            // 연결이 끊기면 멈춘다 (화면 위 배너는 InputStatusView 가 띄움).
            if (!source.IsConnected)
                return;

            clock += Time.unscaledDeltaTime;

            if (flow.Step == CalStep.Done)
            {
                if (clock >= holdUntil)
                    Apply();
                return;
            }

            if (flow.Step == CalStep.Failed)
            {
                if (clock >= holdUntil)
                    flow.Begin(clock);
                Refresh();
                return;
            }

            flow.Tick(source.FilteredSum, clock);

            if (flow.Step == CalStep.Done)
                holdUntil = clock + Config.calReadySeconds;
            else if (flow.Step == CalStep.Failed)
                holdUntil = clock + Config.calRetryDelaySeconds;

            if (character != null)
                character.Apply(flow.LivePercent);

            Refresh();
        }

        private void Refresh()
        {
            CalStep step = flow.Step;
            int trial = flow.TrialNumber;

            if (step != shownStep || trial != shownTrial || flow.RestRetried != shownRetry)
            {
                shownStep = step;
                shownTrial = trial;
                shownRetry = flow.RestRetried;
                ShowMessage(step, trial);
            }

            bool timed = step == CalStep.Rest || step == CalStep.Squeeze;
            if (progressRoot != null)
                progressRoot.SetActive(timed);
            if (progressFill != null && timed)
            {
                Vector2 max = progressFill.anchorMax;
                max.x = flow.StepProgress01;
                progressFill.anchorMax = max;
            }

            int total = flow.TrialTotal;
            for (int i = 0; i < trialDots.Length; i++)
            {
                if (trialDots[i] == null)
                    continue;
                // 점 = 남색 테두리(부모) + 안쪽 채움. 켜고 끄기는 테두리째로.
                Transform dot = trialDots[i].transform.parent != null ? trialDots[i].transform.parent : trialDots[i].transform;
                dot.gameObject.SetActive(i < total && step != CalStep.Rest);
                bool done = i < flow.CompletedTrials || step == CalStep.Done;
                bool now = i == flow.CompletedTrials && (step == CalStep.Squeeze || step == CalStep.GetReady);
                trialDots[i].color = done ? Palette.Green : now ? Palette.Pink : Palette.White;
            }
        }

        private void ShowMessage(CalStep step, int trial)
        {
            switch (step)
            {
                case CalStep.Rest:
                    instruction.Set(flow.RestRetried ? "cal.restAgain" : "cal.rest", null);
                    subText.Set("cal.restSub", null);
                    break;
                case CalStep.GetReady:
                    instruction.Set("cal.getReady", null);
                    subText.SetArgsKey("cal.trial", trial, flow.TrialTotal);
                    break;
                case CalStep.Squeeze:
                    instruction.Set("cal.max", null);
                    subText.SetArgsKey("cal.trial", trial, flow.TrialTotal);
                    break;
                case CalStep.Release:
                    instruction.Set("cal.relax", null);
                    subText.SetArgsKey("cal.trial", flow.CompletedTrials, flow.TrialTotal);
                    break;
                case CalStep.Done:
                    instruction.Set("cal.ready", null);
                    subText.Set(bypass ? "cal.readyMock" : "cal.readySub", null);
                    break;
                case CalStep.Failed:
                    instruction.Set("cal.retry", null);
                    subText.Set(flow.FailReasonKey ?? "cal.tooWeak", null);
                    break;
            }
        }

        private void Apply()
        {
            if (!bypass && source != null)
            {
                source.SetRest(flow.Rest);
                source.SetMax(flow.Max);
                Debug.Log("[Calibration] rest " + flow.Rest.ToString("0.0") + ", max " + flow.Max.ToString("0.0"));
                if (flow.RestAcceptedUnstable)
                    Debug.LogWarning("[Calibration] 휴식값이 계속 흔들려(SD " + flow.LastRestSd.ToString("0") +
                                     ") 재시도 한도 뒤 평균으로 진행했습니다. 센서 배선·잡음을 확인하세요.");
            }

            Continue();
        }

        private void Continue()
        {
            if (finished)
                return;

            finished = true;
            Go(SessionManager.IsActive ? ScreenId.Stage1 : ScreenId.Main);
        }
    }
}
