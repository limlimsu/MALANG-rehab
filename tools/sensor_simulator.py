"""
말랑이(ESP32 + FSR 4개)가 없을 때 쓰는 가짜 센서.

sensor_bridge.py 와 똑같은 형식으로 Unity 에 UDP 를 보낸다:
    device_ms,raw1,raw2,raw3,raw4   (50 Hz, 원시값 0–4095) → 127.0.0.1:5005
그래서 Unity 에서는 "개발용: USB 센서 (UDP 브리지)"를 고르면 실제 센서처럼
EMA 필터 → 개인 보정 → 게임 판정을 그대로 거친다. (모의 입력은 보정을 건너뛴다)

실행 (창):        python tools/sensor_simulator.py
창 없이 패턴만:   python tools/sensor_simulator.py --no-gui --pattern pulse --seconds 30
                  패턴: rest(가만히) · pulse(쥐었다 놓기 반복) · hold(50% 버티기) · calib(보정 흉내)

창에서 쥐기:
  - 분홍 말랑이를 마우스로 누르고 있기 (위쪽을 누를수록 세게)
  - 키보드 1 살짝 · 2 보통 · 3 세게 · Space 꾹 (이 창이 선택돼 있어야 함)
  - 아래 "목표 힘" 슬라이더로 고정
설정으로 바꿔 볼 수 있는 것:
  - 손 힘(사람마다 다른 최대값) → 보정이 사람마다 맞춰지는지
  - 휴식값, 잡음, 쥐는 위치 쏠림, 오래 쥐면 값이 흐르는 드리프트(FSR 특성)
  - 배선 반대(누르면 값이 줄어듦), 전송 끊기(연결 끊김 배너 확인)
"""

import argparse
import random
import socket
import sys
import time

CHANNELS = 4
RAW_MAX = 4095
SEND_HZ = 50
RISE_PER_S = 5.0   # 손에 힘이 들어가는 속도 (0→1 기준, 초당)
FALL_PER_S = 7.0   # 힘이 빠지는 속도
LEVELS = {"1": 0.30, "2": 0.50, "3": 0.72, "space": 1.0}  # 살짝·보통·세게·꾹 (손 힘 대비)


class Ball:
    """손 힘(0–1)을 받아 FSR 4채널 원시값을 만든다."""

    def __init__(self):
        self.rest = 40          # 채널당 휴식값
        self.strength = 2200    # 채널당 있는 힘껏 쥐었을 때 값 (사람마다 다름)
        self.noise = 12         # 채널당 잡음 (±)
        self.imbalance = 0.2    # 쥐는 위치 쏠림 0–1
        self.drift_per_s = 0.0  # 쥐고 있는 동안 늘어나는 비율 (초당, 예: 0.02 = 2%)
        self.reversed = False   # 누르면 값이 줄어드는 배선
        self.force = 0.0        # 지금 손 힘 0–1
        self.held_for = 0.0

    def step(self, target, dt):
        rate = RISE_PER_S if target > self.force else FALL_PER_S
        delta = target - self.force
        self.force += max(-rate * dt, min(rate * dt, delta))
        self.held_for = self.held_for + dt if self.force > 0.1 else 0.0

    def channels(self):
        k = self.imbalance
        weights = [1 + k, 1 + 0.3 * k, 1 - 0.7 * k, 1 - 0.6 * k]  # 위·왼쪽에 힘이 더 실림
        mean = sum(weights) / len(weights)
        drift = 1 + self.drift_per_s * self.held_for
        # FSR 은 힘에 비례하지 않고 처음에 빨리 오른다 (분압 회로) → 살짝 휜 곡선
        curve = 1 - (1 - self.force) ** 1.6
        values = []
        for w in weights:
            v = self.rest + (self.strength - self.rest) * curve * (w / mean) * drift
            v += random.uniform(-self.noise, self.noise)
            v = int(round(max(0, min(RAW_MAX, v))))
            values.append(RAW_MAX - v if self.reversed else v)
        return values


class Sender:
    def __init__(self, port):
        self.sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
        self.target = ("127.0.0.1", port)
        self.start = time.monotonic()
        self.sent = 0

    def send(self, values):
        ms = int((time.monotonic() - self.start) * 1000)
        line = ",".join(str(v) for v in [ms] + values)
        self.sock.sendto(line.encode("ascii"), self.target)
        self.sent += 1
        return line


# ---------------- 창 없이: 정해진 패턴 ----------------

def pattern_target(name, t):
    if name == "rest":
        return 0.0
    if name == "hold":
        return 0.5 if (t % 8) < 5 else 0.0
    if name == "pulse":  # 1단계 몬스터처럼 쥐고 놓기
        return 0.9 if (t % 2.5) < 0.6 else 0.0
    if name == "calib":  # 휴식 2.5초 → 있는 힘껏 3번 (보정 화면 흐름)
        if t < 2.5:
            return 0.0
        phase = (t - 2.5) % 5.0
        return 1.0 if 0.8 < phase < 3.6 else 0.0
    raise ValueError(name)


def run_headless(args):
    ball = Ball()
    ball.strength = args.strength
    ball.reversed = args.reversed
    sender = Sender(args.udp_port)
    print(f"UDP 127.0.0.1:{args.udp_port} 로 '{args.pattern}' 패턴 전송 ({args.seconds}초, Ctrl+C 종료)")
    t0 = time.monotonic()
    next_at = t0
    last_print = t0
    try:
        while True:
            now = time.monotonic()
            t = now - t0
            if args.seconds and t >= args.seconds:
                break
            ball.step(pattern_target(args.pattern, t), 1 / SEND_HZ)
            line = sender.send(ball.channels())
            if now - last_print >= 1.0:
                print(f"{t:5.1f}s | 힘 {ball.force * 100:5.1f}% | {line}")
                last_print = now
            next_at += 1 / SEND_HZ
            time.sleep(max(0.0, next_at - time.monotonic()))
    except KeyboardInterrupt:
        pass
    print(f"전송 종료 ({sender.sent}줄)")


# ---------------- 창 ----------------

def run_gui(args):
    import tkinter as tk

    ball = Ball()
    ball.strength = args.strength
    ball.reversed = args.reversed
    sender = Sender(args.udp_port)

    root = tk.Tk()
    root.title("말랑이 센서 시뮬레이터 → Unity UDP %d" % args.udp_port)
    root.configure(bg="#DCEBFF")

    state = {"mouse": None, "keys": set(), "sending": True, "next_at": time.monotonic(),
             "last": time.monotonic(), "rate_n": 0, "rate_t": time.monotonic(), "hz": 0.0}

    # --- 말랑이 패드 ---
    pad = tk.Canvas(root, width=360, height=300, bg="#DCEBFF", highlightthickness=0)
    pad.grid(row=0, column=0, rowspan=8, padx=16, pady=16)
    body = pad.create_oval(60, 60, 300, 260, fill="#FF86AE", outline="")
    pad.create_text(180, 285, text="누르고 있기 = 쥐기 (위쪽일수록 세게)", fill="#262A63")
    force_text = pad.create_text(180, 30, text="", fill="#262A63", font=("Segoe UI", 16, "bold"))

    def mouse_level(event):
        # 패드 아래쪽 = 30%, 위쪽 = 100%
        return max(0.3, min(1.0, 1.0 - (event.y - 60) / 200 * 0.7))

    def on_press(event):
        state["mouse"] = mouse_level(event)

    def on_drag(event):
        if state["mouse"] is not None:
            state["mouse"] = mouse_level(event)

    def on_release(_):
        state["mouse"] = None

    pad.bind("<ButtonPress-1>", on_press)
    pad.bind("<B1-Motion>", on_drag)
    pad.bind("<ButtonRelease-1>", on_release)

    def key_name(event):
        return "space" if event.keysym == "space" else event.char

    root.bind("<KeyPress>", lambda e: state["keys"].add(key_name(e)) if key_name(e) in LEVELS else None)
    root.bind("<KeyRelease>", lambda e: state["keys"].discard(key_name(e)))

    # --- 설정 ---
    def slider(row, label, lo, hi, value, step, apply):
        tk.Label(root, text=label, bg="#DCEBFF", fg="#262A63").grid(row=row, column=1, sticky="w")
        s = tk.Scale(root, from_=lo, to=hi, resolution=step, orient="horizontal", length=260,
                     bg="#DCEBFF", highlightthickness=0, command=lambda v: apply(float(v)))
        s.set(value)
        s.grid(row=row, column=2, padx=8)
        return s

    target_slider = slider(0, "목표 힘 % (0 = 손 뗌)", 0, 100, 0, 1, lambda v: None)
    slider(1, "손 힘 (채널당 최대 원시값)", 300, 4000, ball.strength, 50,
           lambda v: setattr(ball, "strength", v))
    slider(2, "휴식값 (채널당)", 0, 600, ball.rest, 10, lambda v: setattr(ball, "rest", v))
    slider(3, "잡음 (±)", 0, 150, ball.noise, 1, lambda v: setattr(ball, "noise", v))
    slider(4, "쥐는 위치 쏠림", 0, 1, ball.imbalance, 0.05, lambda v: setattr(ball, "imbalance", v))
    slider(5, "드리프트 (쥐는 동안 %/초)", 0, 5, 0, 0.5, lambda v: setattr(ball, "drift_per_s", v / 100))

    reversed_var = tk.BooleanVar(value=ball.reversed)
    tk.Checkbutton(root, text="배선 반대 (누르면 값이 줄어듦)", variable=reversed_var, bg="#DCEBFF",
                   command=lambda: setattr(ball, "reversed", reversed_var.get())).grid(row=6, column=1,
                                                                                    columnspan=2, sticky="w")
    sending_var = tk.BooleanVar(value=True)
    tk.Checkbutton(root, text="전송 (끄면 Unity 에 '연결 끊김')", variable=sending_var, bg="#DCEBFF",
                   command=lambda: state.update(sending=sending_var.get())).grid(row=7, column=1,
                                                                             columnspan=2, sticky="w")

    status = tk.Label(root, text="", bg="#262A63", fg="white", font=("Consolas", 11), anchor="w",
                      justify="left")
    status.grid(row=8, column=0, columnspan=3, sticky="we", padx=16, pady=(0, 8))
    tk.Label(root, text="키보드: 1 살짝 · 2 보통 · 3 세게 · Space 꾹 (이 창을 클릭해 둔 상태에서)",
             bg="#DCEBFF", fg="#4A5080").grid(row=9, column=0, columnspan=3, pady=(0, 12))

    # 체크박스에 키보드 포커스가 남으면 Space(꾹)가 체크박스를 토글해 버린다 (배선 반대가 켜짐).
    # → 체크박스·슬라이더는 포커스를 받지 않고, 클릭이 끝나면 포커스를 창으로 돌려놓는다.
    root.bind_class("Checkbutton", "<Key-space>", "")
    for widget in root.winfo_children():
        if isinstance(widget, (tk.Checkbutton, tk.Scale)):
            widget.configure(takefocus=0)
    root.bind_all("<ButtonRelease-1>", lambda e: root.after_idle(root.focus_set), add="+")
    root.focus_set()

    def target_now():
        levels = [LEVELS[k] for k in state["keys"] if k in LEVELS]
        if state["mouse"] is not None:
            levels.append(state["mouse"])
        levels.append(target_slider.get() / 100)
        return max(levels)

    def tick():
        now = time.monotonic()
        dt = now - state["last"]
        state["last"] = now
        ball.step(target_now(), dt)
        values = ball.channels()

        if state["sending"]:
            sender.send(values)
            state["rate_n"] += 1
        if now - state["rate_t"] >= 1.0:
            state["hz"] = state["rate_n"] / (now - state["rate_t"])
            state["rate_n"], state["rate_t"] = 0, now

        # 말랑이가 눌리는 모양
        squash = ball.force * 40
        pad.coords(body, 60 - squash * 0.6, 60 + squash, 300 + squash * 0.6, 260)
        pad.itemconfigure(force_text, text=f"손 힘 {ball.force * 100:4.0f}%")
        status.configure(text=f" {'전송 중' if state['sending'] else '전송 멈춤'} {state['hz']:4.1f} Hz → "
                              f"127.0.0.1:{args.udp_port}   채널 {values}   합 {sum(values)}")

        # 50 Hz 유지 (tk 타이머는 조금씩 밀리므로 목표 시각 기준으로 다음 호출)
        state["next_at"] += 1 / SEND_HZ
        delay = state["next_at"] - time.monotonic()
        if delay < -0.1:
            state["next_at"] = time.monotonic()
            delay = 0
        root.after(max(1, int(delay * 1000)), tick)

    tick()
    root.mainloop()


def main():
    parser = argparse.ArgumentParser(description="말랑이 센서 시뮬레이터 (UDP)")
    parser.add_argument("--udp-port", type=int, default=5005, help="Unity 수신 포트 (GameConfig.udpPort)")
    parser.add_argument("--strength", type=float, default=2200, help="채널당 최대 원시값 (손 힘)")
    parser.add_argument("--reversed", action="store_true", help="누르면 값이 줄어드는 배선")
    parser.add_argument("--no-gui", action="store_true", help="창 없이 패턴만 보낸다")
    parser.add_argument("--pattern", default="pulse", choices=["rest", "pulse", "hold", "calib"])
    parser.add_argument("--seconds", type=float, default=0, help="창 없이 보낼 시간 (0 = 계속)")
    args = parser.parse_args()

    if args.no_gui:
        run_headless(args)
    else:
        try:
            run_gui(args)
        except ImportError:
            print("tkinter 가 없어 창을 열 수 없습니다. --no-gui 로 실행하세요.", file=sys.stderr)
            sys.exit(1)


if __name__ == "__main__":
    main()
