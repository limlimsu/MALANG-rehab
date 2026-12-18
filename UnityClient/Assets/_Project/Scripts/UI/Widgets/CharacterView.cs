using System.Collections;
using Malang.Core;
using Malang.Input;
using UnityEngine;

namespace Malang.UI
{
    /// <summary>
    /// 캐릭터 "말랑이". 실시간 힘에 따라 눌린다 (SPEC §8.2):
    /// scaleX = 1 + g·characterSquishX, scaleY = 1 - g·characterSquishY (기준점: 몸 아래쪽)
    /// 표정: 졸린 눈(오늘 재활을 마친 뒤) + Zzz. 성장: sproutLevel 부터 머리 위 새싹 (발표자료 16쪽).
    /// </summary>
    public class CharacterView : MonoBehaviour
    {
        private const float MinChange = 0.01f;
        private const float SproutPopSeconds = 0.45f;

        [SerializeField] private RectTransform squish;
        [SerializeField] private bool followGrip = true;
        [SerializeField] private GameObject eyesOpen;
        [SerializeField] private GameObject eyesSleepy;
        [SerializeField] private RectTransform sprout;

        private float lastGrip = -1f;
        private Coroutine sproutRoutine;

        /// <summary>false 면 실시간 힘을 따르지 않고 Apply 로만 눌린다 (보정 화면).</summary>
        public bool FollowGrip
        {
            get { return followGrip; }
            set { followGrip = value; }
        }

        private void OnDisable()
        {
            Apply(0f);
            if (sproutRoutine != null)
            {
                StopCoroutine(sproutRoutine);
                sproutRoutine = null;
                if (sprout != null)
                    sprout.localScale = Vector3.one;
            }
        }

        private void Update()
        {
            if (!followGrip)
                return;

            IGripInput input = GripSource.Input;
            Apply(input != null ? input.Grip : 0f);
        }

        public void Apply(float g)
        {
            if (squish == null || Mathf.Abs(g - lastGrip) < MinChange)
                return;

            lastGrip = g;
            GameConfig config = GameConfig.Get();
            squish.localScale = new Vector3(1f + g * config.characterSquishX, 1f - g * config.characterSquishY, 1f);
        }

        public void SetSleepy(bool sleepy)
        {
            if (eyesOpen != null)
                eyesOpen.SetActive(!sleepy);
            if (eyesSleepy != null)
                eyesSleepy.SetActive(sleepy);
        }

        public void SetSprout(bool visible)
        {
            if (sprout == null)
                return;

            if (sproutRoutine != null)
            {
                StopCoroutine(sproutRoutine);
                sproutRoutine = null;
            }

            sprout.gameObject.SetActive(visible);
            sprout.localScale = Vector3.one;
        }

        /// <summary>새싹이 쏙 돋아난다 (레벨업 연출).</summary>
        public void PopSprout()
        {
            if (sprout == null)
                return;

            sprout.gameObject.SetActive(true);
            if (sproutRoutine != null)
                StopCoroutine(sproutRoutine);
            if (isActiveAndEnabled)
                sproutRoutine = StartCoroutine(Pop());
        }

        private IEnumerator Pop()
        {
            for (float t = 0f; t < SproutPopSeconds; t += Time.unscaledDeltaTime)
            {
                float k = t / SproutPopSeconds;
                float s = k < 0.6f ? Mathf.Lerp(0f, 1.25f, k / 0.6f) : Mathf.Lerp(1.25f, 1f, (k - 0.6f) / 0.4f);
                sprout.localScale = new Vector3(s, s, 1f);
                yield return null;
            }

            sprout.localScale = Vector3.one;
            sproutRoutine = null;
        }
    }
}
