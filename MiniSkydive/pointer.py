"""One offline pointer move in physical screen pixels. Windows x64 only.

Modified for Sufler from MiG-NJU/MiniSkydive at commit
ea8252910bd03098c0fe0563aabea74e0f2f65fd, Apache-2.0.
See NOTICE.txt for the retained definitions and changes.
"""
from __future__ import annotations

import ctypes
import sys
import time

SYNTHETIC_WIN_TAG = 0x534B5944  # "SKYD"
INPUT_MOUSE = 0
MOUSEEVENTF_MOVE = 0x0001
MOUSEEVENTF_VIRTUALDESK = 0x4000
MOUSEEVENTF_ABSOLUTE = 0x8000
SM_XVIRTUALSCREEN = 76
SM_YVIRTUALSCREEN = 77
SM_CXVIRTUALSCREEN = 78
SM_CYVIRTUALSCREEN = 79

_ULONG_PTR = ctypes.c_uint64 if ctypes.sizeof(ctypes.c_void_p) == 8 else ctypes.c_uint32


class _MOUSEINPUT(ctypes.Structure):
    _fields_ = [
        ("dx", ctypes.c_int32),
        ("dy", ctypes.c_int32),
        ("mouseData", ctypes.c_uint32),
        ("dwFlags", ctypes.c_uint32),
        ("time", ctypes.c_uint32),
        ("dwExtraInfo", _ULONG_PTR),
    ]


class _INPUT_UNION(ctypes.Union):
    # MOUSEINPUT is the largest member of INPUT on x64.
    _fields_ = [("mi", _MOUSEINPUT)]


class _INPUT(ctypes.Structure):
    _fields_ = [
        ("type", ctypes.c_uint32),
        ("u", _INPUT_UNION),
    ]


class _POINT(ctypes.Structure):
    _fields_ = [("x", ctypes.c_long), ("y", ctypes.c_long)]


_DPI_INITIALIZED = False


def enable_windows_dpi_awareness() -> None:
    """Enable Per-Monitor DPI Awareness v2 on Windows so physical pixels == SendInput coordinates."""
    global _DPI_INITIALIZED
    if _DPI_INITIALIZED or sys.platform != "win32":
        return
    _DPI_INITIALIZED = True
    try:
        user32 = ctypes.windll.user32  # type: ignore[attr-defined]
        # DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = (DPI_AWARENESS_CONTEXT)-4
        if hasattr(user32, "SetProcessDpiAwarenessContext"):
            if user32.SetProcessDpiAwarenessContext(ctypes.c_void_p(-4 & ((1 << (ctypes.sizeof(ctypes.c_void_p) * 8)) - 1))):
                return
    except Exception:
        pass
    try:
        ctypes.windll.shcore.SetProcessDpiAwareness(2)  # type: ignore[attr-defined]
        return
    except Exception:
        pass
    try:
        ctypes.windll.user32.SetProcessDPIAware()  # type: ignore[attr-defined]
    except Exception:
        pass


def get_windows_virtual_bounds() -> tuple[int, int, int, int]:
    """Return `(vx, vy, vw, vh)` across the entire Windows virtual desktop."""
    enable_windows_dpi_awareness()
    user32 = ctypes.windll.user32  # type: ignore[attr-defined]
    vx = int(user32.GetSystemMetrics(SM_XVIRTUALSCREEN))
    vy = int(user32.GetSystemMetrics(SM_YVIRTUALSCREEN))
    vw = int(user32.GetSystemMetrics(SM_CXVIRTUALSCREEN))
    vh = int(user32.GetSystemMetrics(SM_CYVIRTUALSCREEN))
    if vw <= 0 or vh <= 0:
        raise RuntimeError("virtual screen unavailable")
    return (vx, vy, vw, vh)


def _get_windows_cursor_pos() -> tuple[int, int] | None:
    if sys.platform != "win32":
        return None
    try:
        pt = _POINT(0, 0)
        if ctypes.windll.user32.GetCursorPos(ctypes.byref(pt)):  # type: ignore[attr-defined]
            return (int(pt.x), int(pt.y))
    except Exception:
        pass
    return None


def normalize_to_win32_absolute(
    px: int,
    py: int,
    virtual_bounds: tuple[int, int, int, int],
) -> tuple[int, int]:
    """Convert virtual-desktop pixel `(px, py)` into `0..65535` `MOUSEEVENTF_VIRTUALDESK` coordinates."""
    vx, vy, vw, vh = virtual_bounds
    vw, vh = max(2, vw), max(2, vh)
    ax = int(round(((px - vx) * 65535.0) / float(vw - 1)))
    ay = int(round(((py - vy) * 65535.0) / float(vh - 1)))
    return (max(0, min(65535, ax)), max(0, min(65535, ay)))


class WindowsExecutor:
    """MiniSkydive Windows executor restricted to one absolute movement packet."""
    def _send_inputs(self, items: list[_INPUT]) -> None:
        if len(items) != 1 or items[0].type != INPUT_MOUSE:
            raise RuntimeError("invalid packet")
        mi = items[0].u.mi
        if mi.dwFlags != (MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK) or mi.mouseData:
            raise RuntimeError("invalid movement flags")
        arr = (_INPUT * len(items))(*items)
        sent = ctypes.windll.user32.SendInput(len(items), arr, ctypes.sizeof(_INPUT))
        if sent != 1:
            raise RuntimeError("SendInput failed")

    def _mouse_input(self, flags: int, dx: int = 0, dy: int = 0, data: int = 0) -> _INPUT:
        inp = _INPUT()
        inp.type = INPUT_MOUSE
        inp.u.mi = _MOUSEINPUT(
            dx=dx,
            dy=dy,
            mouseData=ctypes.c_uint32(data & 0xFFFFFFFF).value,
            dwFlags=flags,
            time=0,
            dwExtraInfo=SYNTHETIC_WIN_TAG,
        )
        return inp

    def _move_abs(self, px: int, py: int) -> None:
        ax, ay = normalize_to_win32_absolute(px, py, get_windows_virtual_bounds())
        self._send_inputs([self._mouse_input(MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK, ax, ay)])


# Sufler additions. Esc and all five physical mouse buttons have priority.
_STOP_KEYS = (0x1B, 0x01, 0x02, 0x04, 0x05, 0x06)
_DURATION = 0.450
_FRAMES = 27


def _configure(user32):
    user32.GetCursorPos.argtypes = [ctypes.POINTER(_POINT)]
    user32.GetCursorPos.restype = ctypes.c_int
    user32.GetAsyncKeyState.argtypes = [ctypes.c_int]
    user32.GetAsyncKeyState.restype = ctypes.c_short
    user32.GetForegroundWindow.argtypes = []
    user32.GetForegroundWindow.restype = ctypes.c_void_p
    user32.MonitorFromPoint.argtypes = [_POINT, ctypes.c_uint32]
    user32.MonitorFromPoint.restype = ctypes.c_void_p
    user32.GetSystemMetrics.argtypes = [ctypes.c_int]
    user32.GetSystemMetrics.restype = ctypes.c_int
    user32.SendInput.argtypes = [ctypes.c_uint32, ctypes.POINTER(_INPUT), ctypes.c_int]
    user32.SendInput.restype = ctypes.c_uint32


def _point(start, end, frame):
    # Continuous 0.45-of-remaining correction, retimed for the presenter.
    # Smooth the start and scale the finite series to reach the exact endpoint.
    t = max(0, min(_FRAMES, frame)) / _FRAMES
    steps = 4.0
    u = t * t * (3 - 2 * t)
    progress = (1 - (1 - 0.45) ** (steps * u)) / (1 - (1 - 0.45) ** steps)
    return tuple(round(a + (b - a) * progress) for a, b in zip(start, end))


def _on_screen(user32, pos, bounds):
    x, y = pos
    left, top, width, height = bounds
    return (left <= x < left + width and top <= y < top + height
            and bool(user32.MonitorFromPoint(_POINT(x, y), 0)))


def _stopped(user32, window, expected, actual):
    if not window or user32.GetForegroundWindow() != window or actual is None:
        return True
    if any(user32.GetAsyncKeyState(key) & 0x8000 for key in _STOP_KEYS):
        return True
    # Win32 absolute coordinates can land one physical pixel off.
    return max(abs(a - b) for a, b in zip(actual, expected)) > 1


def _glide(user32, target, executor, bounds_fn, cursor_fn, clock, sleep):
    window = user32.GetForegroundWindow()
    bounds = bounds_fn()
    if not _on_screen(user32, target, bounds):
        return 2
    start = cursor_fn()
    if start is None or _stopped(user32, window, start, start):
        return 3
    # Resolve the entire trajectory before moving. Never jump a gap between displays.
    path = [_point(start, target, i) for i in range(1, _FRAMES + 1)]
    if not all(_on_screen(user32, p, bounds) for p in path):
        return 3
    expected = start
    began = clock()
    for i, pos in enumerate(path, start=1):
        due = began + _DURATION * i / _FRAMES
        sleep(max(0, due - clock()))
        if clock() > due + 0.100 or bounds_fn() != bounds:
            return 3
        if _stopped(user32, window, expected, cursor_fn()):
            return 3
        if pos != expected:
            executor._move_abs(*pos)
            expected = pos
    sleep(0.016)
    return 3 if _stopped(user32, window, expected, cursor_fn()) else 0


def _check():
    # No real screen queries, sleeps or SendInput calls in this test.
    def require(value):
        if not value:
            raise RuntimeError("MiniSkydive self-test failed")

    bounds = (-1920, -120, 3840, 1200)
    require(normalize_to_win32_absolute(-1920, -120, bounds) == (0, 0))
    require(normalize_to_win32_absolute(1919, 1079, bounds) == (65535, 65535))
    require(ctypes.sizeof(_INPUT) == 40 and ctypes.sizeof(_MOUSEINPUT) == 32)
    if sys.platform == "win32":
        require(ctypes.sizeof(_POINT) == 8)
        _configure(ctypes.windll.user32)

    class SimulatedDisplay:
        now = 0.0
        pos = (-1000, 300)
        moves = 0
        key = None
        window = 12
        interfere = False

        def GetForegroundWindow(self):
            return self.window

        def MonitorFromPoint(self, pt, flags):
            return 1

        def GetAsyncKeyState(self, key):
            return 0x8000 if key == self.key else 0

        def _move_abs(self, x, y):
            require(x >= self.pos[0] and y <= self.pos[1])
            self.moves += 1
            self.pos = (x, y)

        def wait(self, seconds):
            self.now += seconds
            if self.interfere and self.moves == 3:
                self.pos = (1000, 900)

        def run(self, target=(1010, -50)):
            return _glide(self, target, self, lambda: bounds, lambda: self.pos, lambda: self.now, self.wait)

    sim = SimulatedDisplay()
    require(sim.run() == 0 and sim.pos == (1010, -50) and sim.moves > 20)
    require(0.45 <= sim.now <= 0.48)
    sim = SimulatedDisplay()
    require(sim.run((1920, 100)) == 2 and not sim.moves)
    for key in _STOP_KEYS:
        sim.key = key
        require(sim.run() == 3 and not sim.moves)
    sim.key = None
    sim.window = None
    require(sim.run() == 3 and not sim.moves)
    sim = SimulatedDisplay()
    sim.interfere = True
    require(sim.run() == 3 and sim.moves == 3)
    if sys.stdout is not None:
        print("MiniSkydive OK (offline, no input sent)")
    return 0


def main(args):
    if args == ["--check"]:
        return _check()
    if len(args) != 2 or not all(s.isascii() and 1 <= len(s) <= 11 and
                                 s.removeprefix("-").isdecimal() for s in args):
        return 2
    if sys.platform != "win32" or ctypes.sizeof(ctypes.c_void_p) != 8:
        return 4
    user32 = ctypes.windll.user32
    _configure(user32)
    enable_windows_dpi_awareness()
    return _glide(user32, tuple(map(int, args)), WindowsExecutor(),
                  get_windows_virtual_bounds, _get_windows_cursor_pos, time.monotonic, time.sleep)


if __name__ == "__main__":
    try:
        raise SystemExit(main(sys.argv[1:]))
    except KeyboardInterrupt:
        raise SystemExit(3)
    except (OSError, RuntimeError, AttributeError, ctypes.ArgumentError):
        raise SystemExit(4)
