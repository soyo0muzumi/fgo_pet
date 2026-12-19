"""Bounded text extraction for user-selected, staged documents."""

from io import BytesIO
from pathlib import Path
import stat
import subprocess
import sys
from xml.etree import ElementTree
from zipfile import BadZipFile, ZipFile

from .state import Fault, safe_path


PDF_MIME = "application/pdf"
DOCX_MIME = "application/vnd.openxmlformats-officedocument.wordprocessingml.document"
DOCUMENTS = {PDF_MIME: (".pdf", b"%PDF-"), DOCX_MIME: (".docx", b"PK\x03\x04")}
MAX_SOURCE = 8 * 1024 * 1024
MAX_XML = 4 * 1024 * 1024
MAX_EXCERPT = 12_000
WORD = "{http://schemas.openxmlformats.org/wordprocessingml/2006/main}"


def read_document(item, root):
    if item.get("mime") == "text/plain" and item.get("fileType") in ("md", "txt", "csv"):
        extension, signature = "." + item["fileType"], b""
    elif item.get("mime") in DOCUMENTS:
        extension, signature = DOCUMENTS[item["mime"]]
    else:
        raise Fault("INVALID_ATTACHMENT")
    value = item.get("localPath")
    if not isinstance(value, str) or not value:
        raise Fault("INVALID_ATTACHMENT")
    path = Path(value)
    staged = Path(root) / "runtime" / "staged"
    if (not path.is_absolute() or ".." in path.parts or path.parent != staged or
            path.suffix.lower() != extension or ":" in path.name):
        raise Fault("INVALID_ATTACHMENT", "Document was not staged.")
    try:
        info = safe_path(path).stat()
        if not stat.S_ISREG(info.st_mode) or not 0 < info.st_size <= MAX_SOURCE:
            raise Fault("INVALID_ATTACHMENT", "Document size or type is unsupported.")
        with path.open("rb") as selected:
            payload = selected.read(MAX_SOURCE + 1)
    except (OSError, ValueError, Fault) as error:
        raise Fault("INVALID_ATTACHMENT", "Document could not be read safely.") from error
    if len(payload) > MAX_SOURCE or not payload.startswith(signature):
        raise Fault("INVALID_ATTACHMENT", "Document format does not match.")
    if not signature:
        try:
            text = payload.decode("utf-8-sig")
        except UnicodeError as error:
            raise Fault("INVALID_ATTACHMENT") from error
        if not text.strip() or any(ord(c) < 32 and c not in "\r\n\t" for c in text):
            raise Fault("INVALID_ATTACHMENT")
    return extension, payload


def document_excerpt(item, root):
    extension, payload = read_document(item, root)
    text = _pdf(payload) if extension == ".pdf" else _docx(payload)
    text = "".join(char for char in text if char >= " " or char in "\r\n\t").strip()
    if not text:
        raise Fault("DOCUMENT_NO_TEXT", "The document has no readable text.")
    return text[:MAX_EXCERPT]


class _NoDtdTree(ElementTree.TreeBuilder):
    def doctype(self, name, pubid, system):
        raise ElementTree.ParseError("Document type declarations are forbidden.")


def _docx(payload):
    try:
        with ZipFile(BytesIO(payload)) as archive:
            entries = archive.infolist()
            if len(entries) > 256 or sum(entry.file_size for entry in entries) > 32 * 1024 * 1024:
                raise Fault("INVALID_ATTACHMENT", "Document exceeds ZIP limits.")
            documents = [entry for entry in entries if entry.filename == "word/document.xml"]
            if len(documents) != 1 or not 0 < documents[0].file_size <= MAX_XML:
                raise Fault("INVALID_ATTACHMENT", "Document XML is missing or too large.")
            with archive.open(documents[0]) as document:
                xml = document.read(MAX_XML + 1)
        if len(xml) > MAX_XML:
            raise Fault("INVALID_ATTACHMENT", "Document XML is too large.")
        root = ElementTree.fromstring(xml, parser=ElementTree.XMLParser(target=_NoDtdTree()))
        body = root.find(WORD + "body")
        if root.tag != WORD + "document" or body is None:
            raise Fault("INVALID_ATTACHMENT", "Document XML is invalid.")
        return "\n".join("".join(node.text or "" for node in paragraph.iter(WORD + "t"))
                         for paragraph in body.iter(WORD + "p"))
    except (BadZipFile, ElementTree.ParseError, NotImplementedError, RuntimeError, ValueError) as error:
        raise Fault("INVALID_ATTACHMENT", "Document XML or ZIP is invalid.") from error


def _pdf(payload):
    try:
        # Send bytes over stdin and discard parser diagnostics, which may contain document content.
        result = subprocess.run([sys.executable, "-m", __name__], input=payload,
                                stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, timeout=10, check=False,
                                creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
    except (OSError, subprocess.TimeoutExpired) as error:
        raise Fault("DOCUMENT_PARSE_FAILED", "PDF could not be parsed within its limits.") from error
    if result.returncode == 2:
        raise Fault("DOCUMENT_PARSER_UNAVAILABLE", "PDF text extraction requires pypdf in the Hermes environment.")
    if result.returncode != 0:
        raise Fault("DOCUMENT_PARSE_FAILED", "PDF could not be parsed safely.")
    return result.stdout.decode("utf-8")


def _pdf_worker():
    try:
        from pypdf import PdfReader
    except ImportError:
        return 2
    try:
        reader = PdfReader(BytesIO(sys.stdin.buffer.read(MAX_SOURCE)), strict=True)
        if reader.is_encrypted:
            return 1
        excerpt = ""
        for page in reader.pages[:5]:
            excerpt += "\n" + page.extract_text()[:MAX_EXCERPT]
            if len(excerpt) >= MAX_EXCERPT:
                break
        sys.stdout.buffer.write(excerpt.strip()[:MAX_EXCERPT].encode("utf-8", errors="replace"))
        return 0
    except Exception:
        return 1


if __name__ == "__main__":
    raise SystemExit(_pdf_worker())
