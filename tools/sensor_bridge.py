"""
ESP32의 FSR 원시값을 Unity로 전송한다.

준비: pip install -r tools/requirements.txt   (pyserial, 처음 한 번)
실행: python tools/sensor_bridge.py            (ESP32 포트를 자동으로 찾는다)
      python tools/sensor_bridge.py --port COM3  (포트를 직접 지정)
종료: Ctrl+C
아두이노 시리얼 모니터는 먼저 닫는다.

입력 및 출력: device_ms,raw1,raw2,...,rawN  (N = 4 또는 5)
펌웨어 전송 주기: 20 ms (50 Hz). 받은 줄은 지연 없이 바로 전달한다.
Unity 수신 주소: 127.0.0.1:5005
"""

import argparse
import socket
import sys
import time

try:
    import serial
    from serial.tools import list_ports
except ImportError:
    print("pyserial 이 없습니다. 먼저 한 번 설치하세요:\n    pip install -r tools/requirements.txt\n"
          "(또는 pip install pyserial - 'serial' 이라는 다른 패키지가 아니라 pyserial 입니다)")
    sys.exit(1)

MIN_CHANNELS = 4
MAX_CHANNELS = 5
RAW_MAX = 4095
STATUS_INTERVAL_S = 1.0  # 콘솔 출력 주기. 50 Hz 전부 출력하면 전달이 늦어진다.

parser = argparse.ArgumentParser()
parser.add_argument("--port", help="ESP32 포트, 예: COM3 (생략하면 자동으로 찾는다)")
parser.add_argument("--udp-port", type=int, default=5005, help="Unity 수신 포트")
args = parser.parse_args()

ESPRESSIF_VID = 0x303A  # ESP32-C3 내장 USB
USB_SERIAL_VIDS = {0x1A86, 0x10C4, 0x0403}  # CH340 · CP210x · FTDI (USB-시리얼 칩이 달린 보드)


def find_port():
    ports = list(list_ports.comports())
    if not ports:
        print("연결된 시리얼 포트가 없습니다. USB 케이블(충전 전용이 아닌 데이터용인지)과 ESP32 연결을 확인하세요.")
        sys.exit(1)
    for group in ({ESPRESSIF_VID}, USB_SERIAL_VIDS):
        found = [p for p in ports if p.vid in group]
        if len(found) == 1:
            return found[0].device
    print("ESP32 포트를 하나로 정할 수 없습니다. --port 로 지정하세요. 지금 보이는 포트:")
    for p in ports:
        print(f"  {p.device:8} {p.description}")
    sys.exit(1)


if not args.port:
    args.port = find_port()
    print(f"ESP32 포트 자동 선택: {args.port}")

udp = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
target = ("127.0.0.1", args.udp_port)

try:
    # timeout을 짧게 두어 Ctrl+C에 빨리 반응하게 한다.
    with serial.Serial(args.port, 115200, timeout=0.1) as esp32:
        esp32.reset_input_buffer()  # 연결 전에 쌓인 오래된 줄은 버린다.
        print(f"{args.port} → Unity UDP {args.udp_port} 전송 중 (Ctrl+C로 종료)")

        sent = 0
        last_status = time.monotonic()
        last_values = []
        started = time.monotonic()
        warned = False

        while True:
            line = esp32.readline().decode("utf-8", errors="replace").strip()
            parts = line.split(",")
            channels = len(parts) - 1

            # 시간 1개 + 센서값 4~5개가 있는 줄만 사용한다.
            if (channels < MIN_CHANNELS or channels > MAX_CHANNELS
                    or not all(part.isdigit() for part in parts)):
                if not warned and sent == 0 and time.monotonic() - started > 3:
                    warned = True
                    print("3초 동안 센서 값이 안 들어옵니다. fsr_four 펌웨어가 올라갔는지, Arduino IDE에서 "
                          "'USB CDC On Boot: Enabled'로 업로드했는지, 시리얼 모니터를 닫았는지 확인하세요.")
                continue

            raw_values = [int(value) for value in parts[1:]]
            if any(value > RAW_MAX for value in raw_values):
                continue

            udp.sendto(line.encode("ascii"), target)
            sent += 1
            last_values = raw_values

            now = time.monotonic()
            if now - last_status >= STATUS_INTERVAL_S:
                rate = sent / (now - last_status)
                print(f"{rate:5.1f} Hz | 센서값:", *last_values)
                sent = 0
                last_status = now

except serial.SerialException as e:
    print(f"{args.port} 를 열 수 없습니다: {e}\n"
          "Arduino 시리얼 모니터나 다른 브리지 창이 포트를 쓰고 있으면 닫고 다시 실행하세요.")
    sys.exit(1)
except KeyboardInterrupt:
    print("\n센서 전송 종료")
finally:
    udp.close()
