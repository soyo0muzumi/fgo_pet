"""Exercise a locally built portable candidate offline in a fresh, disposable profile."""
import argparse
import ctypes
from ctypes import wintypes
from datetime import datetime, timezone
from hashlib import sha256
import json
import os
from pathlib import Path
import subprocess
import tempfile
import time
import uuid
from zipfile import ZipFile

import psutil


def surfaces(pid):
    """Count visible top-level surfaces of this test instance only. No window text or pixels."""
    api = ctypes.windll.user32
    callback = ctypes.WINFUNCTYPE(wintypes.BOOL, wintypes.HWND, wintypes.LPARAM)
    api.IsWindowVisible.argtypes = [wintypes.HWND]
    api.GetWindowRect.argtypes = [wintypes.HWND, ctypes.POINTER(wintypes.RECT)]
    seen = []

    @callback
    def visit(hwnd, unused):
        bounds = wintypes.RECT()
        if (api.IsWindowVisible(hwnd) and api.GetWindowRect(hwnd, ctypes.byref(bounds))
                and bounds.right - bounds.left >= 60 and bounds.bottom - bounds.top >= 60):
            seen.append(hwnd)
        return True

    for thread in psutil.Process(pid).threads():
        api.EnumThreadWindows(thread.id, visit, 0)
    return len(seen)


def process_kind(child, host_pid):
    if child.pid == host_pid:
        return 'desktop'
    try:
        if child.name().lower() != 'msedgewebview2.exe':
            return 'other'
        # Only emit fixed labels. Never persist arguments, paths or raw process IDs.
        roles = {'--type=gpu-process': 'gpu', '--type=renderer': 'renderer',
                 '--type=utility': 'utility', '--type=crashpad-handler': 'crashpad'}
        for arg in child.cmdline():
            if arg.startswith('--type='):
                return roles.get(arg, 'webview_other')
        return 'browser'
    except psutil.AccessDenied:
        return 'unknown'


def check_release(root, seconds, stream):
    run_id = uuid.uuid4().hex[:12]
    def report(stage, result, **metrics):
        print(json.dumps(dict(time=datetime.now(timezone.utc).isoformat(), request=run_id,
                              stage=stage, result=result, **metrics)), file=stream, flush=True)

    checksum = dict((name.replace('\\', '/'), value)
                    for value, name in (line.split('  ', 1) for line in
                                       (root/'SHA256SUMS.txt').read_text('ascii').splitlines()))
    def verified(name):
        path = root/name
        if sha256(path.read_bytes()).hexdigest().upper() != checksum[name]:
            raise ValueError('RELEASE_HASH_MISMATCH')
        return path

    archive = verified('Mash-Portable-win-x64.zip')
    pack = verified('MashDesktop/role-packs/default-mash.fgopetpack')
    verified('Mash-Setup.exe')
    verified('BUILD.json')
    host = verified('MashDesktop/Mash.exe')
    work = Path(tempfile.mkdtemp(prefix='mash-' + run_id + '-'))
    with ZipFile(archive) as z:
        names = set()
        for entry in z.infolist():
            name = entry.filename
            parts = name.split('/')
            if (name.casefold() in names or not name.startswith('MashDesktop/') or
                    '\\' in name or ':' in name or any(p in ('', '.', '..') or p.endswith((' ', '.')) for p in parts)
                    or any(p.lower() in {'data', 'role-packs', 'profile', '__pycache__'} for p in parts)
                    or Path(name).suffix.lower() in ('.db', '.sqlite', '.log', '.pdb', '.fgopetpack')):
                raise ValueError('INVALID_ARCHIVE_ENTRY')
            names.add(name.casefold())
            source = host if name == 'MashDesktop/Mash-Portable.exe' else root/name
            if z.read(entry) != source.read_bytes():
                raise ValueError('PORTABLE_CONTENT_MISMATCH')
        z.extractall(work)
    report('package', 'verified', files=len(names), archive_sha256=checksum[archive.name], duration=seconds)
    app = work/'MashDesktop'
    exe = app/'Mash-Portable.exe'
    data = app/'Data'
    (app/'role-packs').mkdir()
    (app/'role-packs'/pack.name).write_bytes(pack.read_bytes())
    env = dict(os.environ, MASH_HERMES_ROOT=str(work/'missing'), MASH_START_GATEWAY='0')
    env.pop('MASH_DESKTOP_STATE', None)
    info = subprocess.STARTUPINFO()
    info.dwFlags |= subprocess.STARTF_USESHOWWINDOW
    info.wShowWindow = 0

    def start():
        return subprocess.Popen([exe, '--offline'], cwd=app, env=env, startupinfo=info,
                                stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)

    def stop(process):
        if process.poll() is None:
            process.terminate()
            process.wait(timeout=15)

    def live(process):
        if process.poll() is not None:
            report('process', 'unexpected_exit', exit_code=process.returncode)
            raise RuntimeError('PROCESS_EXIT')
        if ((data/'startup-error.log').exists() or
                (data/'runtime/stage-endpoint.json').exists()):
            raise RuntimeError('UNEXPECTED_OFFLINE_STATE')

    ready = data/'Packages/official.mash.paladin/1.0.11/stage/chibi.json'
    started = time.monotonic()
    first = start()
    try:
        report('launch', 'offline')
        windows = 0
        while not (ready.is_file() and (data/'runtime.db').is_file()):
            live(first)
            if windows < 2:
                count = surfaces(first.pid)
                if count > windows:
                    windows = count
                    report('window', 'visible', count=count, seconds=round(time.monotonic()-started, 2))
            if time.monotonic() - started > 60:
                raise TimeoutError('PORTABLE_STATE_MISSING')
            time.sleep(.1)
        report('storage', 'isolated', pack_ready_seconds=round(time.monotonic()-started, 2))
        second = start()
        try:
            if second.wait(timeout=15) != 0:
                raise RuntimeError('SECOND_INSTANCE_FAILED')
            live(first)
            report('single_instance', 'ok')
        finally:
            stop(second)
        time.sleep(5)
        process = psutil.Process(first.pid)
        cpu = {}
        labels = {}
        previous = {}
        def sample():
            nonlocal previous
            rows = {}
            total = 0
            for child in [process] + process.children(recursive=True):
                try:
                    key = (child.pid, child.create_time())
                    if key not in labels:
                        labels[key] = ('p' + str(len(labels)), process_kind(child, process.pid))
                    tag, kind = labels[key]
                    clocks = child.cpu_times()
                    memory = child.memory_info()
                    cpu[key] = clocks.user + clocks.system
                    total += memory.private
                    rows[tag] = dict(kind=kind, private_mib=round(memory.private/1048576, 1),
                                     resident_mib=round(memory.rss/1048576, 1),
                                     cpu_seconds=round(cpu[key], 3))
                except psutil.NoSuchProcess:
                    continue
                except psutil.AccessDenied:
                    report('sampling', 'partial', code='ACCESS_DENIED')
            jumps = {tag: round(row['private_mib']-previous[tag]['private_mib'], 1)
                     for tag, row in rows.items() if tag in previous
                     and abs(row['private_mib']-previous[tag]['private_mib']) >= 64}
            report('process_tree', 'sample', processes=rows, windows=surfaces(first.pid),
                   added=sorted(rows.keys()-previous.keys()), removed=sorted(previous.keys()-rows.keys()),
                   changes_mib=jumps, private_mib=round(total/1048576, 1))
            previous = rows
            return round(total/1048576, 1)
        before = peak = sample()
        baseline = sum(cpu.values())
        begin = last = sampled = time.monotonic()
        gap_count = 0
        last_cpu = baseline
        while time.monotonic()-begin < seconds:
            time.sleep(min(5, max(0, seconds-(time.monotonic()-begin))))
            live(first)
            current = sample()
            peak = max(peak, current)
            now = time.monotonic()
            if now - sampled > 30:
                gap_count += 1
                report('sampling', 'gap', seconds=round(now-sampled, 1))
            sampled = now
            if now - last >= (15 if last == begin else 60):
                total = sum(cpu.values())
                report('idle', 'running', private_mib=current, elapsed=int(now-begin),
                       cpu_percent_of_one_core=round((total-last_cpu)*100/(now-last), 2))
                last, last_cpu = now, total
        duration = time.monotonic()-begin
        report('idle', 'survived', seconds=int(duration), gaps=gap_count, initial_private_mib=before,
               final_private_mib=current, peak_private_mib=peak,
               cpu_percent_of_one_core=round((sum(cpu.values())-baseline)*100/duration, 2))
    finally:
        stop(first)
    marker = data/'isolation-check.txt'
    marker.write_text(run_id, encoding='ascii')
    again = start()
    try:
        time.sleep(7)
        live(again)
        if not ready.is_file() or marker.read_text('ascii') != run_id:
            raise RuntimeError('PROFILE_NOT_RETAINED')
        report('offline_restart', 'retained')
        report('summary', 'incomplete' if gap_count else 'completed', duration=int(duration),
               peak_private_mib=peak, gaps=gap_count, restart='ok')
    finally:
        stop(again)


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('release', type=Path)
    parser.add_argument('--evidence', type=Path)
    parser.add_argument('--seconds', type=int, default=60)
    args = parser.parse_args()
    if args.seconds < 1:
        parser.error('Expected a positive sample duration')
    import sys
    from contextlib import nullcontext
    destination = args.evidence.open('x', encoding='utf8') if args.evidence else nullcontext(sys.stdout)
    with destination as stream:
        try:
            check_release(args.release.resolve(strict=True), args.seconds, stream)
        except Exception as error:
            print(json.dumps(dict(time=datetime.now(timezone.utc).isoformat(), stage='verify',
                                  result='failed', code=type(error).__name__)), file=stream, flush=True)
            raise
