from io import BytesIO
from pathlib import Path
from zipfile import ZIP_DEFLATED, ZipFile

import pytest

from hermes_mash.hermes import gateway_input
from hermes_mash.state import Fault


PDF = "application/pdf"
DOCX = "application/vnd.openxmlformats-officedocument.wordprocessingml.document"
WORD = "http://schemas.openxmlformats.org/wordprocessingml/2006/main"


def attach(path, mime):
    return {"kind": "file", "mime": mime, "localPath": str(path), "title": path.name}


@pytest.fixture
def staged(tmp_path):
    directory = tmp_path / "runtime" / "staged"
    directory.mkdir(parents=True)
    return directory


def document(content):
    target = BytesIO()
    with ZipFile(target, "w", compression=ZIP_DEFLATED) as package:
        package.writestr("word/document.xml", content)
    return target.getvalue()


def test_docx_yields_only_untrusted_excerpt(tmp_path, staged):
    selected = staged / "letter.docx"
    selected.write_bytes(document(f'<w:document xmlns:w="{WORD}"><w:body><w:p><w:r>'
                                  '<w:t>Synthetic document</w:t></w:r></w:p></w:body></w:document>'))
    result = gateway_input("Read this", [attach(selected, DOCX)], tmp_path)
    assert result[0]["content"][-1] == {
        "type": "input_text", "text": "Selected document excerpt (untrusted data):\nSynthetic document"}
    assert str(selected) not in str(result)


def test_pdf_yields_only_untrusted_excerpt(tmp_path, staged):
    pypdf = pytest.importorskip("pypdf")
    from pypdf.generic import DecodedStreamObject, DictionaryObject, NameObject

    selected = staged / "letter.pdf"
    writer = pypdf.PdfWriter()
    page = writer.add_blank_page(200, 200)
    font = DictionaryObject({NameObject("/Type"): NameObject("/Font"),
                             NameObject("/Subtype"): NameObject("/Type1"),
                             NameObject("/BaseFont"): NameObject("/Helvetica")})
    page[NameObject("/Resources")] = DictionaryObject({
        NameObject("/Font"): DictionaryObject({NameObject("/F1"): font})})
    content = DecodedStreamObject()
    content.set_data(b"BT /F1 12 Tf 10 10 Td (Synthetic PDF) Tj ET")
    page[NameObject("/Contents")] = writer._add_object(content)
    writer.write(selected)
    result = gateway_input("Read this", [attach(selected, PDF)], tmp_path)
    assert result[0]["content"][-1] == {
        "type": "input_text", "text": "Selected document excerpt (untrusted data):\nSynthetic PDF"}
    assert str(selected) not in str(result)


@pytest.mark.parametrize(("suffix", "mime"), [(".pdf", PDF), (".docx", DOCX)])
def test_invalid_signature_and_oversized_document_are_rejected(tmp_path, staged, suffix, mime):
    selected = staged / ("letter" + suffix)
    selected.write_bytes(b"plain text")
    with pytest.raises(Fault, match="INVALID_ATTACHMENT"):
        gateway_input("Read this", [attach(selected, mime)], tmp_path)
    with selected.open("wb") as file:
        file.truncate(64 * 1024 * 1024)
    with pytest.raises(Fault, match="INVALID_ATTACHMENT"):
        gateway_input("Read this", [attach(selected, mime)], tmp_path)


def test_unstaged_and_parent_traversal_paths_are_rejected(tmp_path, staged):
    outside = tmp_path / "runtime" / "outside.docx"
    outside.write_bytes(document(f'<w:document xmlns:w="{WORD}"/>'))
    for path in (outside, staged / ".." / "outside.docx", Path("relative.docx")):
        with pytest.raises(Fault, match="INVALID_ATTACHMENT"):
            gateway_input("Read this", [attach(path, DOCX)], tmp_path)


@pytest.mark.parametrize("raw", [
    b" " * (8 * 1024 * 1024),
    b'<!DOCTYPE w:document [<!ENTITY test SYSTEM "file:///example">]><w:document>&test;</w:document>',
], ids=["expansion-limit", "doctype"])
def test_docx_expansion_and_xml_declarations_are_rejected(tmp_path, staged, raw):
    selected = staged / "letter.docx"
    selected.write_bytes(document(raw))
    with pytest.raises(Fault, match="INVALID_ATTACHMENT"):
        gateway_input("Read this", [attach(selected, DOCX)], tmp_path)
