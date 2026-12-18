using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Malang.Core
{
    /// <summary>
    /// 아동 한 명의 진행 기록 (profile.json). 레벨·경험치·최고 기록·오늘 완료 여부·현재 난이도.
    /// 해당 없는 난이도 값은 0 (= GameConfig 기본값 사용).
    /// </summary>
    [Serializable]
    public class Profile
    {
        public string childCode = string.Empty;
        public int level = 1;
        public int xp;
        /// <summary>지금까지 가장 높은 세션 점수 합 (몬스터 + 로켓 + 리듬 성공).</summary>
        public int bestTotal;
        /// <summary>마지막으로 오늘의 코스를 끝낸 날 (yyyy-MM-dd, 기기 현지 시각).</summary>
        public string lastDoneDate = string.Empty;
        public int sessionCount;

        public float s2BandWidth;
        public float s3WindowMs;
        /// <summary>최근 시행 결과 (1 성공 / 0 실패), 오래된 것부터.</summary>
        public List<int> s2Recent = new List<int>();
        public List<int> s3Recent = new List<int>();
    }

    /// <summary>
    /// 진행 기록 저장소. Application.persistentDataPath/profile.json.
    /// 처음 실행하면(파일 없음) 시연용 프로필로 시작한다.
    /// </summary>
    public static class ProgressStore
    {
        private const string FileName = "profile.json";

        private static Profile current;

        public static event Action Changed;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            current = null;
            Changed = null;
        }

        public static string FilePath => Path.Combine(Application.persistentDataPath, FileName);

        public static Profile Current
        {
            get
            {
                if (current == null)
                    Load();
                return current;
            }
        }

        public static string Today => DateTime.Now.ToString("yyyy-MM-dd");

        public static bool TodayDone => Current.lastDoneDate == Today;

        public static void Load()
        {
            current = null;
            try
            {
                if (File.Exists(FilePath))
                    current = JsonUtility.FromJson<Profile>(File.ReadAllText(FilePath));
            }
            catch (Exception e)
            {
                Debug.LogWarning("ProgressStore: profile.json 을 읽지 못해 시연용 프로필로 시작합니다. " + e.Message);
                current = null;
            }

            if (current == null)
            {
                current = CreateDemo(GameConfig.Get());
                Save();
            }

            if (current.s2Recent == null)
                current.s2Recent = new List<int>();
            if (current.s3Recent == null)
                current.s3Recent = new List<int>();
        }

        public static void Save()
        {
            if (current == null)
                return;

            try
            {
                File.WriteAllText(FilePath, JsonUtility.ToJson(current, true));
            }
            catch (Exception e)
            {
                Debug.LogError("ProgressStore: profile.json 저장 실패 " + e.Message);
            }

            Changed?.Invoke();
        }

        /// <summary>시연용 프로필로 되돌린다 (다음 체험자). 난이도·최근 결과도 기본값으로.</summary>
        public static void ResetDemo()
        {
            current = CreateDemo(GameConfig.Get());
            Save();
        }

        public static Profile CreateDemo(GameConfig config)
        {
            return new Profile
            {
                childCode = config.demoChildCode,
                level = Mathf.Max(1, config.demoLevel),
                xp = Mathf.Max(0, config.demoXp),
                bestTotal = Mathf.Max(0, config.demoBestTotal),
                lastDoneDate = string.Empty,
                sessionCount = 0,
                s2BandWidth = config.s2BandWidth,
                s3WindowMs = config.s3WindowMs
            };
        }
    }

    /// <summary>부스 시연 설정 (기기에 저장). 짧은 코스 여부.</summary>
    public static class DemoSettings
    {
        private const string PrefShortCourse = "malang.demo.shortCourse";

        public static bool ShortCourse
        {
            get
            {
                bool fallback = GameConfig.Get().demoShortCourseDefault;
                return PlayerPrefs.GetInt(PrefShortCourse, fallback ? 1 : 0) == 1;
            }
            set
            {
                PlayerPrefs.SetInt(PrefShortCourse, value ? 1 : 0);
                PlayerPrefs.Save();
            }
        }
    }
}
