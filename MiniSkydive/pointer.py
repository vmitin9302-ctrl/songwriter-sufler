"""Guarded offline pointer moves in physical screen pixels. Windows x64 only.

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


# Check F8 here as well as in the WPF window, even when its dispatcher is busy.
_STOP_KEYS = (0x77, 0x1B, 0x01, 0x02, 0x04, 0x05, 0x06)
_FPS = 120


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


def _frames(start, end):
    # Short movements should not consume the same time as crossing a monitor.
    dx, dy = end[0] - start[0], end[1] - start[1]
    distance = (dx * dx + dy * dy) ** 0.5
    return min(42, round(6 + 0.75 * distance ** 0.5)) if distance else 0


def _point(start, end, frame, frames):
    # Continuous 0.45-of-remaining correction, retimed for the presenter.
    # Smooth the start and scale the finite series to reach the exact endpoint.
    t = frame / frames
    steps = 1.5
    u = t * t * (3 - 2 * t)
    progress = (1 - (1 - 0.45) ** (steps * u)) / (1 - (1 - 0.45) ** steps)
    dx, dy = end[0] - start[0], end[1] - start[1]
    # Let the longer axis lead gently on a diagonal. Both components stay
    # monotone, with zero endpoint velocity. Cap the bend at 12 pixels,
    # and keep fine corrections straight.
    short = min(abs(dx), abs(dy))
    bend = 0.0
    if short >= 64:
        bend = min(12.0 / short, 0.035) * (4 * progress * (1 - progress)) ** 2
    tx = progress - bend if abs(dx) < abs(dy) else progress
    ty = progress - bend if abs(dy) <= abs(dx) else progress
    return round(start[0] + dx * tx), round(start[1] + dy * ty)


def _monitor(user32, pos, bounds):
    x, y = pos
    left, top, width, height = bounds
    if left <= x < left + width and top <= y < top + height:
        return user32.MonitorFromPoint(_POINT(x, y), 0)


def _connected(user32, a, b, bounds):
    # For each diagonal step also test the two pixels touching the corner.
    # Never cut across a one-pixel notch or two screens meeting at a point.
    dx, dy = b[0] - a[0], b[1] - a[1]
    n = max(abs(dx), abs(dy))
    x, y = a
    for i in range(1, n + 1):
        u, v = round(a[0] + dx * i / n), round(a[1] + dy * i / n)
        if not _monitor(user32, (u, v), bounds):
            return False
        if x != u and y != v and (not _monitor(user32, (x, v), bounds)
                                  or not _monitor(user32, (u, y), bounds)):
            return False
        x, y = u, v
    return True


def _rectangle(user32, pos, screen, bounds):
    # Each Windows monitor is a rectangle. Locate its inclusive physical
    # edges by bisection; a second screen can never share the same HMONITOR.
    def edge(axis, outside):
        inside = pos[axis]
        while abs(outside - inside) > 1:
            mid = (outside + inside) // 2
            p = (mid, pos[1]) if axis == 0 else (pos[0], mid)
            if _monitor(user32, p, bounds) == screen:
                inside = mid
            else:
                outside = mid
        return inside

    return tuple((edge(i, bounds[i] - 1), edge(i, bounds[i] + bounds[i + 2])) for i in (0, 1))


def _crossing(a, b, start, target):
    # Pick two *adjacent* pixels across a shared edge, preferably away
    # from corners. Each approach remains inside one physical display.
    for axis in (0, 1):
        j = 1 - axis
        low = max(a[j][0], b[j][0])
        high = min(a[j][1], b[j][1])
        if low > high:
            continue
        for side in (0, 1):
            x, u = a[axis][side], b[axis][1 - side]
            if u - x != 2 * side - 1:
                continue
            span = target[axis] - start[axis]
            fraction = max(0, min(1, (x - start[axis]) / span)) if span else 0.5
            mid = round(start[j] + fraction * (target[j] - start[j]))
            margin = min(24, (high - low) // 2)
            y = min(high - margin, max(low + margin, mid))
            return ((x, y), (u, y)) if axis == 0 else ((y, x), (y, u))


def _detour(user32, start, target, bounds, first, last):
    # A three-display desktop needs at most one intervening monitor. If
    # there is no shared edge, only search pixels touching the start screen.
    a = _rectangle(user32, start, first, bounds)
    b = _rectangle(user32, target, last, bounds)
    direct = _crossing(a, b, start, target)
    if direct:
        return direct + (target,)
    seen = {first, last}
    for axis in (0, 1):
        low, high = a[1 - axis]
        for outside in (a[axis][0] - 1, a[axis][1] + 1):
            if not bounds[axis] <= outside < bounds[axis] + bounds[axis + 2]:
                continue
            for y in range(low, high + 1):
                p = (outside, y) if not axis else (y, outside)
                middle = _monitor(user32, p, bounds)
                if not middle or middle in seen:
                    continue
                seen.add(middle)
                c = _rectangle(user32, p, middle, bounds)
                enter = _crossing(a, c, start, target)
                leave = _crossing(c, b, start, target)
                if enter and leave:
                    return enter + leave + (target,)
    return ()


def _route(user32, start, first, waypoints, bounds):
    path = []
    previous = first
    for end in waypoints:
        last = start
        frames = _frames(start, end)
        if max(abs(start[0] - end[0]), abs(start[1] - end[1])) == 1:
            frames = 1
        for i in range(1, frames + 1):
            pos = _point(start, end, i, frames)
            monitor = _monitor(user32, pos, bounds)
            if not monitor or (monitor != previous and not _connected(user32, last, pos, bounds)):
                return None
            path.append((pos, monitor))
            last, previous = pos, monitor
        start = end
    return path


def _stopped(user32, window, expected, actual):
    if not window or user32.GetForegroundWindow() != window or actual is None:
        return True
    if any(user32.GetAsyncKeyState(key) & 0x8000 for key in _STOP_KEYS):
        return True
    # Win32 absolute coordinates can land one physical pixel off.
    return max(abs(a - b) for a, b in zip(actual, expected)) > 1


def _glide(user32, target, executor, bounds_fn, cursor_fn, clock, sleep):
    # Optional expected start position catches a manual takeover while C#
    # was still resolving a target or the interpreter was starting.
    origin = target[2:] or None
    target = target[:2]
    window = user32.GetForegroundWindow()
    bounds = bounds_fn()
    destination = _monitor(user32, target, bounds)
    if not destination:
        return 2
    start = cursor_fn()
    if start is None or _stopped(user32, window, origin or start, start):
        return 3
    previous = _monitor(user32, start, bounds)
    if not previous:
        return 3
    # Resolve the entire trajectory before moving. Never jump a gap between displays.
    path = _route(user32, start, previous, (target,), bounds)
    if path is None and previous != destination:
        waypoints = _detour(user32, start, target, bounds, previous, destination)
        if waypoints:
            path = _route(user32, start, previous, waypoints, bounds)
    if path is None or (path and path[-1] != (target, destination)):
        return 3
    frames = len(path)
    expected = start
    began = clock()
    for i, (pos, monitor) in enumerate(path, start=1):
        due = began + i / _FPS
        delay = due - clock()
        if delay > 0:
            sleep(delay)
        now = clock()
        if (now > due + 0.100 or bounds_fn() != bounds
                or _monitor(user32, target, bounds) != destination
                or _monitor(user32, pos, bounds) != monitor):
            return 3
        actual = cursor_fn()
        if _stopped(user32, window, expected, actual) or _monitor(user32, actual, bounds) != previous:
            return 3
        # If Windows woke us late, don't burst stale packets into the recorder.
        # Do not skip either side of a seam. Recheck the actual segment
        # before sending, even if prior frames were late or Windows rounded.
        if (i < frames and now >= began + (i + 1) / _FPS
                and previous == monitor == path[i][1]):
            continue
        if pos != expected:
            if previous != monitor:
                if (not _connected(user32, actual, pos, bounds)
                        or bounds_fn() != bounds or cursor_fn() != actual
                        or _stopped(user32, window, expected, actual)):
                    return 3
            executor._move_abs(*pos)
            expected, previous = pos, monitor
    sleep(0.016)
    actual = cursor_fn()
    if (_stopped(user32, window, target, actual) or bounds_fn() != bounds
            or _monitor(user32, actual, bounds) != destination):
        return 3
    return 0


def _target(args):
    if len(args) == 2 and all(s.isascii() and 1 <= len(s) <= 11 and
                              s.removeprefix("-").isdecimal() for s in args):
        result = tuple(map(int, args))
        if all(-2147483648 <= x <= 2147483647 for x in result):
            return result


def _session(source, sink, move):
    # One in-flight request from the parent's anonymous pipe. No commands,
    # names or saved targets, and no continuation after any failed move.
    while line := source.readline(50):
        target = None
        if line.endswith(b"\n") and line.isascii():
            fields = line[:-1].removesuffix(b"\r").decode("ascii").split(" ")
            if len(fields) == 4:
                target, anchor = _target(fields[:2]), _target(fields[2:])
                target = target + anchor if target and anchor else None
            else:
                target = _target(fields)
        status = move(target) if target is not None else 2
        sink.write(f"{status}\n".encode("ascii"))
        sink.flush()
        if status:
            return status
    return 0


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
        gap = None
        switch = False
        hit_stop = False

        def GetForegroundWindow(self):
            return self.window

        def MonitorFromPoint(self, pt, flags):
            if pt.x == self.gap:
                return None
            return 1 if pt.x < 0 else 2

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
            if self.switch and self.moves == 3:
                self.window = 13
            if self.hit_stop and self.moves == 3:
                self.key = 0x77

        def run(self, target=(1010, -50)):
            return _glide(self, target, self, lambda: bounds, lambda: self.pos, lambda: self.now, self.wait)

    sim = SimulatedDisplay()
    require(sim.run() == 0 and sim.pos == (1010, -50) and sim.moves > 20)
    require(0.33 <= sim.now <= 0.37)
    sim = SimulatedDisplay()
    require(sim.run(sim.pos) == 0 and sim.moves == 0 and sim.now == 0.016)
    require(sim.run((-960, 300)) == 0 and sim.pos == (-960, 300) and sim.now < 0.14)
    sim = SimulatedDisplay()
    sim.gap = 0
    require(sim.run() == 3 and not sim.moves)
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
    sim = SimulatedDisplay()
    sim.switch = True
    require(sim.run() == 3 and sim.moves == 3)
    sim = SimulatedDisplay()
    sim.hit_stop = True
    require(sim.run() == 3 and sim.moves == 3)
    class SteppedDesktop(SimulatedDisplay):
        pos = (-1800, 20)
        # A shallow shared seam on each end of a taller middle screen.
        # The two end displays have no horizontal row in common.
        def MonitorFromPoint(self, pt, flags):
            if pt.x < -200:
                return 1 if pt.y < 70 else None
            if pt.x < 200:
                return 2 if pt.y >= 60 else None
            return 3 if pt.y >= 980 else None

        def _move_abs(self, x, y):
            require(_connected(self, self.pos, (x, y), bounds))
            self.moves += 1
            self.pos = (x, y)

    sim = SteppedDesktop()
    require(sim.run((1850, 1050)) == 0 and sim.pos == (1850, 1050))
    sim = SteppedDesktop()
    sim.hit_stop = True
    require(sim.run((1850, 1050)) == 3 and sim.moves == 3)
    from io import BytesIO
    sim = SimulatedDisplay()
    sink = BytesIO()
    require(_session(BytesIO(b"-995 290\r\n-900 250\n1 2 3\n1 0\n"), sink, sim.run) == 2)
    require(sink.getvalue() == b"0\n0\n2\n" and sim.pos == (-900, 250))
    require(_session(BytesIO(b"1 1"), BytesIO(), sim.run) == 2 and sim.pos == (-900, 250))
    require(_session(BytesIO(b"1 1 -970 250\n"), BytesIO(), sim.run) == 3 and sim.pos == (-900, 250))
    require(_session(BytesIO(b"-880 230 -900 250\n"), BytesIO(), sim.run) == 0 and sim.pos == (-880, 230))
    if sys.stdout is not None:
        print("MiniSkydive OK (offline, no input sent)")
    return 0


def main(args):
    if args == ["--check"]:
        return _check()
    session = args == ["--session"]
    target = _target(args)
    if not session and target is None:
        return 2
    if sys.platform != "win32" or ctypes.sizeof(ctypes.c_void_p) != 8:
        return 4
    user32 = ctypes.windll.user32
    _configure(user32)
    enable_windows_dpi_awareness()
    executor = WindowsExecutor()

    def move(point):
        return _glide(user32, point, executor, get_windows_virtual_bounds,
                      _get_windows_cursor_pos, time.perf_counter, time.sleep)

    if session:
        if sys.stdin is None or sys.stdout is None or sys.stdin.isatty() or sys.stdout.isatty():
            return 4
        return _session(sys.stdin.buffer, sys.stdout.buffer, move)
    return move(target)


if __name__ == "__main__":
    try:
        raise SystemExit(main(sys.argv[1:]))
    except KeyboardInterrupt:
        raise SystemExit(3)
    except (OSError, RuntimeError, AttributeError, ctypes.ArgumentError):
        raise SystemExit(4)
