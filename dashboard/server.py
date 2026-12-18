"""
MALANG Rehab 치료사 대시보드 서버 (부스 시연용, 설치 필요 없음 — 파이썬 표준 라이브러리만 사용)

Unity 앱이 세션을 마칠 때마다 저장하는 sessions/*.json 을 읽어 웹 화면(web/)에 보여 준다.
웹 화면은 3초마다 다시 물어보므로, 체험이 끝나면 새 세션이 바로 목록에 뜬다.

실행:
    python dashboard/server.py            → 브라우저가 http://127.0.0.1:8765 를 연다
    python dashboard/server.py --no-sample  (샘플 아동 기록 없이 실제 세션만)
    python dashboard/server.py --data "D:/다른/sessions/폴더"

샘플 아동(MAL-xx)은 "몇 주 동안 치료한 아이"를 보여 주기 위한 가상 기록이다.
화면에는 항상 '샘플' 표시가 붙고, 실제 파일로 저장되지 않는다.
"""

import argparse
import datetime as dt
import json
import math
import os
import random
import re
import sys
import threading
import webbrowser
from http import HTTPStatus
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer
from urllib.parse import parse_qs, urlparse

HERE = os.path.dirname(os.path.abspath(__file__))
WEB_DIR = os.path.join(HERE, "web")
COMPANY, PRODUCT = "DefaultCompany", "UnityClient"  # ProjectSettings 의 companyName / productName
BOOTH_CODE = "DEMO-01"
ID_PATTERN = re.compile(r"^[A-Za-z0-9_-]{1,64}$")
NONE = -1.0


def default_data_dir():
    """Unity Application.persistentDataPath 와 같은 위치."""
    home = os.path.expanduser("~")
    if sys.platform.startswith("win"):
        base = os.path.join(home, "AppData", "LocalLow", COMPANY, PRODUCT)
    elif sys.platform == "darwin":
        base = os.path.join(home, "Library", "Application Support", COMPANY, PRODUCT)
    else:
        base = os.path.join(home, ".config", "unity3d", COMPANY, PRODUCT)
    return base


# ---------------- 실제 세션 파일 ----------------

class SessionStore:
    """sessions 폴더를 읽는다. 파일이 바뀌지 않았으면 다시 파싱하지 않는다."""

    def __init__(self, data_dir):
        self.data_dir = data_dir
        self.sessions_dir = os.path.join(data_dir, "sessions")
        self.cache = {}  # id -> (mtime, record)
        self.bad_files = []
        self.lock = threading.Lock()

    def scan(self):
        with self.lock:
            found = {}
            bad = []
            if os.path.isdir(self.sessions_dir):
                for name in os.listdir(self.sessions_dir):
                    if not name.endswith(".json"):
                        continue
                    sid = name[:-5]
                    if not ID_PATTERN.match(sid):
                        continue
                    path = os.path.join(self.sessions_dir, name)
                    try:
                        mtime = os.path.getmtime(path)
                        cached = self.cache.get(sid)
                        if cached and cached[0] == mtime:
                            found[sid] = cached
                            continue
                        with open(path, encoding="utf-8-sig") as f:
                            record = json.load(f)
                        if not isinstance(record, dict) or "stages" not in record:
                            raise ValueError("세션 형식이 아님")
                        found[sid] = (mtime, record)
                    except (OSError, ValueError) as e:
                        bad.append(f"{name}: {e}")
            self.cache = found
            self.bad_files = bad
            return {sid: rec for sid, (_, rec) in found.items()}

    def profile(self):
        path = os.path.join(self.data_dir, "profile.json")
        try:
            with open(path, encoding="utf-8-sig") as f:
                return json.load(f)
        except (OSError, ValueError):
            return None


# ---------------- 요약 (목록·추이에 쓰는 값) ----------------

def _num(v):
    return None if v is None or v == NONE or (isinstance(v, float) and math.isnan(v)) else v


def summarize(sid, rec, sample):
    stages = {s.get("stage"): s for s in rec.get("stages", [])}

    def stage_val(n, key):
        s = stages.get(n)
        return _num(s.get(key)) if s else None

    def rate(n):
        s = stages.get(n)
        if not s or not s.get("tries"):
            return None
        return s.get("successes", 0) / s["tries"]

    started = rec.get("startedAt") or ""
    ended = rec.get("endedAt") or ""
    duration = None
    try:
        duration = (dt.datetime.fromisoformat(_trim_iso(ended)) -
                    dt.datetime.fromisoformat(_trim_iso(started))).total_seconds()
    except ValueError:
        pass

    return {
        "id": sid,
        "sample": sample,
        "childCode": rec.get("childCode") or "?",
        "startedAt": _trim_iso(started),
        "durationSec": duration,
        "shortCourse": bool(rec.get("shortCourse")),
        "device": rec.get("device"),
        "calibrated": bool(rec.get("calibrated")),
        "stagesDone": len(stages),
        "totalScore": rec.get("totalScore", 0),
        "newRecord": bool(rec.get("newRecord")),
        "xpGain": rec.get("xpGain", 0),
        "levelBefore": rec.get("levelBefore"),
        "levelAfter": rec.get("levelAfter"),
        "s1Reps": stage_val(1, "repetitions"),
        "s1ReactionMs": stage_val(1, "reactionMsMean"),
        "s1Score": stage_val(1, "score"),
        "s2Mae": stage_val(2, "accuracyMae"),
        "s2HoldSd": stage_val(2, "holdSd"),
        "s2Width": stage_val(2, "bandWidth"),
        "s2Rate": rate(2),
        "s3Mae": stage_val(3, "accuracyMae"),
        "s3TimingMs": stage_val(3, "timingErrMs"),
        "s3WindowMs": stage_val(3, "windowMs"),
        "s3Rate": rate(3),
        "s2WidthNext": _num(rec.get("s2BandWidthNext")),
        "s3WindowNext": _num(rec.get("s3WindowMsNext")),
    }


def _trim_iso(s):
    """C# 'o' 형식(소수점 7자리 + 시간대)을 파이썬이 읽을 수 있게 6자리로 자르고 시간대는 뗀다(현지 시각)."""
    m = re.match(r"^(\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d)(\.\d+)?", s or "")
    if not m:
        return s
    frac = (m.group(2) or "")[:7]
    return m.group(1) + frac


# ---------------- 샘플 아동 (가상 기록) ----------------

SAMPLE_CHILDREN = [
    # code, 이름표, 주 수, 주당 회차, 시작 수준(0 = 가장 어려움 … 1 = 쉬움), 향상 정도, 결석 확률, seed
    ("MAL-07", "꾸준히 참여 · 뚜렷한 향상", 8, 3, 0.95, 0.85, 0.08, 7),
    ("MAL-12", "참여 들쭉날쭉 · 정체", 10, 3, 0.85, 0.25, 0.45, 12),
    ("MAL-03", "시작 3주 차", 3, 3, 1.0, 0.35, 0.10, 3),
]


def build_samples(today):
    """오늘 이전 날짜로 결정적(매번 같은) 가상 기록을 만든다."""
    records = {}
    for code, _, weeks, per_week, start, gain, skip, seed in SAMPLE_CHILDREN:
        rnd = random.Random(seed)
        # 마지막 주 = 이번 주 (어제까지) → "지금도 다니는 아이"로 보이게
        first_monday = today - dt.timedelta(days=today.weekday() + (weeks - 1) * 7)
        days = []
        for w in range(weeks):
            weekday_slots = sorted(rnd.sample(range(5), per_week))  # 평일
            monday = first_monday + dt.timedelta(days=w * 7)
            for d in weekday_slots:
                day = monday + dt.timedelta(days=d)
                if day < today and rnd.random() > skip:
                    days.append(day)

        level, xp, best = 1, 0, 0
        s2w, s3w = 30.0, 300.0
        n = len(days)
        for i, day in enumerate(days):
            p = i / max(1, n - 1)  # 0 → 1 진행
            ease = start - gain * (1 - math.exp(-3 * p)) / (1 - math.exp(-3))  # 1 = 서툼, 0 = 능숙
            noise = lambda scale: rnd.gauss(0, scale)

            mae2 = max(3, 6 + 14 * ease + noise(1.6))
            sd2 = max(2, 3 + 7 * ease + noise(0.8))
            react = max(450, 650 + 900 * ease + noise(90))
            timing = max(20, 40 + 120 * ease + noise(15))
            mae3 = max(3, 5 + 13 * ease + noise(1.6))
            reps = max(4, int(round(16 - 8 * ease + noise(1.5))))
            s2_out = [1 if rnd.random() < 0.95 - 0.45 * ease else 0 for _ in range(3)]
            s3_out = [1 if rnd.random() < 0.92 - 0.5 * ease else 0 for _ in range(12)]

            total = reps + sum(s2_out) + sum(s3_out)
            new_record = total > best
            best = max(best, total)
            xp_gain = 30 * 3 + 50 + (20 if new_record else 0)
            level_before = level
            xp += xp_gain
            while xp >= (150 if level < 5 else 250):
                xp -= 150 if level < 5 else 250
                level += 1

            s2_next = s2w - 5 if sum(s2_out) / 3 >= 0.8 else (s2w + 5 if sum(s2_out) / 3 < 0.5 else s2w)
            s3_next = s3w - 25 if sum(s3_out) / 12 >= 0.8 else (s3w + 25 if sum(s3_out) / 12 < 0.5 else s3w)
            s2_next = min(40.0, max(10.0, s2_next))
            s3_next = min(400.0, max(150.0, s3_next))

            hour = rnd.choice([10, 11, 14, 15, 16])
            start_t = dt.datetime.combine(day, dt.time(hour, rnd.randrange(0, 60, 5)))
            dur = 260 + rnd.randrange(0, 120)
            sid = f"sample_{code}_{start_t:%Y%m%d_%H%M}"
            records[sid] = {
                "schema": 1, "childCode": code,
                "startedAt": start_t.isoformat(), "endedAt": (start_t + dt.timedelta(seconds=dur)).isoformat(),
                "shortCourse": False, "device": "Ble", "calibrated": True,
                "calRest": 150.0 + noise(10), "calMax": 6000 + 2500 * (1 - ease) + noise(300),
                "stages": [
                    {"stage": 1, "tries": reps, "successes": reps, "score": reps, "reactionMsMean": react,
                     "repetitions": reps, "outcomes": []},
                    {"stage": 2, "tries": 3, "successes": sum(s2_out), "score": sum(s2_out), "bandWidth": s2w,
                     "accuracyMae": mae2, "holdSd": sd2, "outcomes": s2_out},
                    {"stage": 3, "tries": 12, "successes": sum(s3_out), "score": sum(s3_out), "windowMs": s3w,
                     "accuracyMae": mae3, "timingErrMs": timing, "outcomes": s3_out},
                ],
                "totalScore": total, "newRecord": new_record, "xpGain": xp_gain,
                "levelBefore": level_before, "levelAfter": level,
                "s2BandWidthNext": s2_next, "s3WindowMsNext": s3_next,
                "traceHz": 20, "_ease": ease, "_dur": dur,
            }
            s2w, s3w = s2_next, s3_next
    return records


def sample_trace(rec):
    """샘플 세션의 힘 곡선 (가상). 단계 구성은 실제 게임과 같다: 쥐었다 놓기 → 유지 → 리듬."""
    ease = rec.get("_ease", 0.5)
    dur = rec.get("_dur", 300)
    rnd = random.Random(rec["startedAt"])
    hz = 20
    t_s, g_s, st_s = [], [], []
    bounds = [0, dur * 0.3, dur * 0.62, dur]
    targets3 = [rnd.choice([25, 50, 80]) for _ in range(40)]
    for i in range(int(dur * hz)):
        t = i / hz
        stage = 1 if t < bounds[1] else (2 if t < bounds[2] else 3)
        wob = rnd.gauss(0, 1.5 + 4 * ease)
        if stage == 1:
            ph = (t % 4.0)
            g = 85 * (1 - ease * 0.4) if 1.0 < ph < 1.8 else 3
        elif stage == 2:
            ph = (t - bounds[1]) % 30
            g = 50 + wob * 1.5 if 2 < ph < 17 else 3
        else:
            k = int((t - bounds[2]) / 2.5)
            ph = (t - bounds[2]) % 2.5
            g = targets3[k % len(targets3)] if ph < 0.9 else 3
        g = max(0.0, min(100.0, g + wob))
        t_s.append(round(t, 2))
        g_s.append(round(g, 1))
        st_s.append(stage)
    return t_s, g_s, st_s


# ---------------- HTTP ----------------

class App:
    def __init__(self, store, samples_enabled):
        self.store = store
        self.samples_enabled = samples_enabled
        self._samples = None
        self._samples_day = None

    def samples(self):
        if not self.samples_enabled:
            return {}
        today = dt.date.today()
        if self._samples_day != today:
            self._samples = build_samples(today)
            self._samples_day = today
        return self._samples

    def overview(self):
        real = self.store.scan()
        sessions = [summarize(sid, rec, False) for sid, rec in real.items()]
        sessions += [summarize(sid, rec, True) for sid, rec in self.samples().items()]
        sessions.sort(key=lambda s: s["startedAt"])

        profile = self.store.profile()
        children = {}
        for s in sessions:
            c = children.setdefault(s["childCode"], {
                "code": s["childCode"], "sample": s["sample"], "sessions": 0,
                "lastAt": None, "level": None, "booth": s["childCode"] == BOOTH_CODE and not s["sample"],
            })
            c["sessions"] += 1
            c["lastAt"] = s["startedAt"]
            c["level"] = s["levelAfter"]
        for code, label, *_ in SAMPLE_CHILDREN:
            if code in children:
                children[code]["label"] = label
        if BOOTH_CODE in children:
            children[BOOTH_CODE]["label"] = "부스 체험자 (시연 프로필)"

        return {
            "now": dt.datetime.now().isoformat(timespec="seconds"),
            "dataDir": self.store.data_dir,
            "sessionsDirExists": os.path.isdir(self.store.sessions_dir),
            "badFiles": self.store.bad_files,
            "profile": profile,
            "children": sorted(children.values(), key=lambda c: (c["sample"], c["code"])),
            "sessions": sessions,
        }

    def session(self, sid):
        if not ID_PATTERN.match(sid or ""):
            return None
        samples = self.samples()
        if sid in samples:
            rec = dict(samples[sid])
            rec["traceT"], rec["traceG"], rec["traceStage"] = sample_trace(rec)
            sample = True
        else:
            real = self.store.scan()
            if sid not in real:
                return None
            rec = real[sid]
            sample = False
        out = {k: v for k, v in rec.items() if not k.startswith("_")}
        out["id"] = sid
        out["sample"] = sample
        out["summary"] = summarize(sid, rec, sample)
        return out


def make_handler(app):
    class Handler(SimpleHTTPRequestHandler):
        def __init__(self, *a, **kw):
            super().__init__(*a, directory=WEB_DIR, **kw)

        def log_message(self, fmt, *args):  # 3초마다 오는 요청으로 콘솔이 넘치지 않게
            if "/api/" not in (self.path or ""):
                super().log_message(fmt, *args)

        def end_headers(self):
            self.send_header("Cache-Control", "no-store")
            super().end_headers()

        def do_GET(self):
            url = urlparse(self.path)
            if url.path == "/api/overview":
                return self._json(app.overview())
            if url.path == "/api/session":
                sid = parse_qs(url.query).get("id", [""])[0]
                rec = app.session(sid)
                if rec is None:
                    return self._json({"error": "세션을 찾을 수 없습니다", "id": sid}, HTTPStatus.NOT_FOUND)
                return self._json(rec)
            if url.path.startswith("/api/"):
                return self._json({"error": "없는 주소"}, HTTPStatus.NOT_FOUND)
            return super().do_GET()

        def _json(self, obj, status=HTTPStatus.OK):
            body = json.dumps(obj, ensure_ascii=False, allow_nan=False, default=str).encode("utf-8")
            self.send_response(status)
            self.send_header("Content-Type", "application/json; charset=utf-8")
            self.send_header("Content-Length", str(len(body)))
            self.end_headers()
            self.wfile.write(body)

    return Handler


def main():
    parser = argparse.ArgumentParser(description="MALANG Rehab 치료사 대시보드 (부스 시연용)")
    parser.add_argument("--port", type=int, default=8765)
    parser.add_argument("--data", default=None, help="Unity persistentDataPath (profile.json, sessions/ 가 있는 폴더)")
    parser.add_argument("--no-sample", action="store_true", help="샘플 아동 기록을 보여 주지 않는다")
    parser.add_argument("--no-browser", action="store_true", help="브라우저를 자동으로 열지 않는다")
    args = parser.parse_args()

    data_dir = os.path.abspath(args.data) if args.data else default_data_dir()
    app = App(SessionStore(data_dir), not args.no_sample)

    try:
        server = ThreadingHTTPServer(("127.0.0.1", args.port), make_handler(app))
    except OSError as e:
        print(f"포트 {args.port} 를 열 수 없습니다 ({e}). 이미 실행 중이면 브라우저에서 http://127.0.0.1:{args.port} 를 여세요.")
        sys.exit(1)

    url = f"http://127.0.0.1:{args.port}/"
    print("MALANG 치료사 대시보드")
    print(f"  주소     : {url}")
    print(f"  세션 폴더: {app.store.sessions_dir}" + ("" if os.path.isdir(app.store.sessions_dir) else "  (아직 없음 - 게임을 한 번 끝내면 생깁니다)"))
    print(f"  샘플 기록: {'켬' if app.samples_enabled else '끔'}")
    print("  종료     : Ctrl+C")
    if not args.no_browser:
        threading.Timer(0.6, lambda: webbrowser.open(url)).start()
    try:
        server.serve_forever()
    except KeyboardInterrupt:
        pass
    finally:
        server.server_close()


if __name__ == "__main__":
    main()
