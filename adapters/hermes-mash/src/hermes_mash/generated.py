"""Validation of newly generated files in a single run's temporary outbox."""
from io import BytesIO
import os
from pathlib import Path
import re
import stat
import subprocess

from .documents import MAX_SOURCE
from .state import Fault, safe_path

PNG_LIMIT = 4 * 1024 * 1024
# Use the same local PDF decoder as the desktop preview. Only bytes cross stdin.
_PDF_CHECK = r"""
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Runtime.WindowsRuntime
$null = [Windows.Data.Pdf.PdfDocument, Windows.Data.Pdf, ContentType=WindowsRuntime]
$stream = New-Object System.IO.MemoryStream
[Console]::OpenStandardInput().CopyTo($stream)
$stream.Position = 0
$ras = [System.IO.WindowsRuntimeStreamExtensions]::AsRandomAccessStream($stream)
$op = [Windows.Data.Pdf.PdfDocument]::LoadFromStreamAsync($ras)
$method = [System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object {
    $_.Name -eq 'AsTask' -and $_.IsGenericMethod -and $_.GetParameters().Count -eq 1 -and
    $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1'
}
$pdf = $method.MakeGenericMethod([Windows.Data.Pdf.PdfDocument]).Invoke($null,@($op)).GetAwaiter().GetResult()
if ($pdf.IsPasswordProtected -or $pdf.PageCount -lt 1) { exit 1 }
$pdf.GetPage(0).Dispose()
"""


def check_binary(name, raw):
    if re.search(rb"(?i)-----BEGIN [\w ]*PRIVATE KEY|(?:api[_-]?key|password|token)\s*[:=]\s*\S+", raw):
        raise Fault("INVALID_DELIVERY")
    try:
        if name.endswith(".png"):
            from PIL import Image
            if not 0 < len(raw) <= PNG_LIMIT or not raw.endswith(b"\0\0\0\0IEND\xaeB\x60\x82"):
                raise Fault("INVALID_DELIVERY")
            # Check IHDR before the decoder can allocate or trigger its bomb limit.
            if len(raw) < 33 or any(int.from_bytes(raw[i:i+4], "big") > 4096 for i in (16, 20)):
                raise Fault("INVALID_DELIVERY")
            with Image.open(BytesIO(raw), formats=["PNG"]) as image:
                if max(image.size) > 4096 or image.width * image.height > 4194304 or image.is_animated:
                    raise Fault("INVALID_DELIVERY")
                image.verify()
            with Image.open(BytesIO(raw), formats=["PNG"]) as image:
                image.load()
        else:
            if (len(raw) > MAX_SOURCE or not raw.startswith(b"%PDF-") or not raw.rstrip().endswith(b"%%EOF")
                    or re.search(rb"/(Encrypt|JavaScript|JS|Launch|EmbeddedFile)\b", raw)):
                raise Fault("INVALID_DELIVERY")
            if os.name == "nt":
                shell = Path(os.environ["SystemRoot"]) / "System32/WindowsPowerShell/v1.0/powershell.exe"
                subprocess.run([str(shell), "-NoProfile", "-NonInteractive", "-Command", _PDF_CHECK],
                               input=raw, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
                               timeout=10, check=True, creationflags=subprocess.CREATE_NO_WINDOW)
            else:
                from pypdf import PdfReader
                from pypdf.errors import PyPdfError
                try:
                    pdf = PdfReader(BytesIO(raw), strict=True)
                    if pdf.is_encrypted or not len(pdf.pages):
                        raise Fault("INVALID_DELIVERY")
                except PyPdfError as error:
                    raise Fault("INVALID_DELIVERY") from error
    except (ImportError, OSError, ValueError, SyntaxError, subprocess.SubprocessError) as error:
        raise Fault("INVALID_DELIVERY") from error


def read_output(folder, name):
    limit = PNG_LIMIT if name.endswith(".png") else MAX_SOURCE
    try:
        path = safe_path(folder / name)
        info = path.lstat()
        if not stat.S_ISREG(info.st_mode) or info.st_nlink != 1 or not 0 < info.st_size <= limit:
            raise Fault("INVALID_DELIVERY")
        with path.open("rb") as source:
            opened = os.fstat(source.fileno())
            if not os.path.samestat(info, opened) or opened.st_nlink != 1:
                raise Fault("INVALID_DELIVERY")
            raw = source.read(limit + 1)
            after = safe_path(path).lstat()
            if (not os.path.samestat(after, opened) or after.st_nlink != 1 or len(raw) != info.st_size
                    or after.st_mtime_ns != info.st_mtime_ns):
                raise Fault("INVALID_DELIVERY")
    except OSError as error:
        raise Fault("INVALID_DELIVERY") from error
    check_binary(name, raw)
    return raw
