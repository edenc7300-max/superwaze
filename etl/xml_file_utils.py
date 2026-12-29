"""Helpers for reading retailer XML files in the formats seen in price feeds."""

from __future__ import annotations

import gzip
import io
import zipfile
from pathlib import Path


def read_xml_container(path: str | Path) -> bytes:
    """Read XML bytes from plain XML, gzip, or zip containers.

    Retailer feeds mostly publish .gz files, but a few official portals sometimes
    return a ZIP payload under a .gz-looking filename. Sniffing the magic bytes
    keeps one bad store file from failing an entire chain import.
    """
    raw = Path(path).read_bytes()

    if raw.startswith(b"\x1f\x8b"):
        return gzip.decompress(raw)

    if raw.startswith(b"PK"):
        with zipfile.ZipFile(io.BytesIO(raw)) as archive:
            names = [
                name
                for name in archive.namelist()
                if not name.endswith("/") and name.lower().endswith((".xml", ".txt"))
            ]
            if not names:
                names = [name for name in archive.namelist() if not name.endswith("/")]
            if not names:
                raise ValueError(f"ZIP file contains no readable XML payload: {path}")
            return archive.read(names[0])

    return raw


def xml_bytes_to_utf8_stream(raw: bytes, encodings: tuple[str, ...]) -> io.BytesIO:
    """Decode XML bytes with fallbacks and return a UTF-8 BytesIO for lxml."""
    if raw[:2] == b"\xff\xfe":
        text = raw.decode("utf-16-le", errors="replace").lstrip("\ufeff")
        return io.BytesIO(text.encode("utf-8"))
    if raw[:2] == b"\xfe\xff":
        text = raw.decode("utf-16-be", errors="replace").lstrip("\ufeff")
        return io.BytesIO(text.encode("utf-8"))
    if raw[:3] == b"\xef\xbb\xbf":
        raw = raw[3:]

    for enc in encodings:
        try:
            text = raw.decode(enc)
            if text.startswith("<?xml"):
                text = text[text.index("?>") + 2 :]
            return io.BytesIO(text.encode("utf-8"))
        except (UnicodeDecodeError, ValueError):
            continue

    return io.BytesIO(raw)
