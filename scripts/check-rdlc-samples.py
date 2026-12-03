"""Validate synthetic renderer output, not physical printer behavior."""
import json
import re
import sys
from pathlib import Path

import pymupdf


root = Path(sys.argv[1])
expected_samples = {
    f"{paper}-{count:03}-items.pdf"
    for paper, counts in (("A4", (1, 10, 50, 100)), ("Thermal80", (1, 3, 5, 10, 50, 100)))
    for count in counts
}
expected_discounted = {"A4-discount.pdf", "Thermal80-discount.pdf"}
assert {path.name for path in root.glob("*.pdf")} == expected_samples | expected_discounted, "Missing or unexpected PDF cases"
samples = sorted(root / name for name in expected_samples)
discounted = sorted(root / name for name in expected_discounted)
cold = sorted((root / "cold").glob("*.pdf"))
assert {path.name for path in cold} == {
    "A4-001-items.pdf", "Thermal80-003-items.pdf", "Thermal80-005-items.pdf"
}, "Missing independent cold-render cases"
for path in samples + cold:
    metadata = json.loads(path.with_suffix(".json").read_text(encoding="utf-8"))
    count, paper = metadata["count"], metadata["paper"]
    with pymupdf.open(path) as pdf:
        text = "\n".join(page.get_text() for page in pdf)
        items = [int(value) for value in re.findall(r"Example product (\d+)\b", text)]
        assert items == list(range(1, count + 1)), (path.name, items)
        assert text.count("TOTAL PAYABLE") == 1, path.name
        assert f"INR {count * 10:.2f}" in text.replace(",", ""), path.name
        page_mm = []
        for page in pdf:
            width = page.rect.width * 25.4 / 72
            height = page.rect.height * 25.4 / 72
            expected_width = 80 if paper == "Thermal80" else 210
            assert abs(width - expected_width) < 1, (path.name, width)
            if paper == "A4":
                assert abs(height - 297) < 1, (path.name, height)
            words = page.get_text("words")
            assert words, f"Empty page: {path.name}"
            bottom = max(word[3] for word in words) * 25.4 / 72
            page_mm.append({"height": round(height, 1), "textBottom": round(bottom, 1),
                            "blankTail": round(height - bottom, 1)})
        if paper == "Thermal80" and count in (1, 3, 10):
            assert len(pdf) == 1, (path.name, len(pdf))
            limit = {1: 110, 3: 130, 10: 180}[count]
            assert page_mm[0]["height"] <= limit, (path.name, page_mm)
        metadata["pages"] = page_mm
        path.with_suffix(".json").write_text(json.dumps(metadata, indent=2), encoding="utf-8")
        assert metadata["firstMs"] >= 0 and metadata["repeatMs"] >= 0, path.name
        print(str(path.relative_to(root)), page_mm,
              f"initial render {metadata['firstMs']:.1f}ms",
              f"repeat render {metadata['repeatMs']:.1f}ms")

# Mixed invoices must print every posted line regardless of inventory policy.
mixed = root / "mixed"
assert {p.name for p in mixed.glob("*.pdf")} == {
    f"{paper}-{count:03}-mixed.pdf"
    for paper in ("A4", "Thermal80") for count in (2, 100)
}
for path in sorted(mixed.glob("*.pdf")):
    meta = json.loads(path.with_suffix(".json").read_text(encoding="utf-8"))
    count, paper = meta["count"], meta["paper"]
    assert meta["untracked"] == count // 2 and meta["elapsedMs"] >= 0
    with pymupdf.open(path) as pdf:
        text = "\n".join(page.get_text() for page in pdf)
        items = [int(n) for n in re.findall(r"Mixed line (\d+)\b", text)]
        assert items == list(range(1, count + 1)), (path.name, items)
        assert text.count("TOTAL PAYABLE") == 1, path.name
        assert f"INR {count * 10:.2f}" in text.replace(",", ""), path.name
        assert "Untracked" not in text and "StockManaged" not in text, path.name
        for page in pdf:
            width = page.rect.width * 25.4 / 72
            assert abs(width - (80 if paper == "Thermal80" else 210)) < 1, path.name
            assert page.get_text("words"), path.name
            if paper == "A4":
                assert abs(page.rect.height * 25.4 / 72 - 297) < 1, path.name
        if count == 2:
            assert len(pdf) == 1, path.name
        print(path.name, "all mixed lines and posted total verified", meta["elapsedMs"], "ms")

# Discount samples have no timing sidecar; inspect the real rendered PDF separately.
for path in discounted:
    with pymupdf.open(path) as pdf:
        assert len(pdf) == 1, path.name
        text = " ".join(pdf[0].get_text().split()).replace(",", "")
        for label, value in (("Subtotal", "1000.00"), ("Discount", "120.00"), ("TOTAL PAYABLE", "880.00")):
            assert re.search(r"\b" + re.escape(label) + r"\s+INR\s+" + re.escape(value) + r"\b", text), (path.name, label, text)
        assert text.count("TOTAL PAYABLE") == 1 and "Packed Water" in text, (path.name, text)
        width = 80 if path.name.startswith("Thermal80") else 210
        assert abs(pdf[0].rect.width * 25.4 / 72 - width) < 1, path.name
        if width == 210:
            assert abs(pdf[0].rect.height * 25.4 / 72 - 297) < 1, path.name
        else:
            assert pdf[0].rect.height * 25.4 / 72 <= 150, path.name
        print(path.name, "posted subtotal, discount, net amount and page geometry verified")

# Converted samples use the same static templates; only the posted data differs.
converted = sorted((root / "converted").glob("*.pdf"))
assert {path.name for path in converted} == {"A4-converted.pdf", "Thermal80-converted.pdf"}
for path in converted:
    with pymupdf.open(path) as pdf:
        assert len(pdf) == 1, path.name
        text = " ".join(pdf[0].get_text().split()).replace(",", "")
        assert text.count("Packed Water") == 2, (path.name, text)
        for expected in ("BOX", "PCS", "220.00", "10.00", "440.00", "30.00", "INR 470.00"):
            assert expected in text, (path.name, expected, text)
        assert text.count("TOTAL PAYABLE") == 1, (path.name, text)
        expected_width = 80 if path.name.startswith("Thermal80") else 210
        assert abs(pdf[0].rect.width * 25.4 / 72 - expected_width) < 1, path.name
        if expected_width == 210:
            assert abs(pdf[0].rect.height * 25.4 / 72 - 297) < 1, path.name
        else:
            assert pdf[0].rect.height * 25.4 / 72 <= 130, path.name
        print(path.name, "selected unit/rate/amount and page geometry verified")

# Credit invoices are original unpaid-at-issue documents, not cash receipts.
credit = sorted((root / "credit").glob("*.pdf"))
assert {path.name for path in credit} == {"A4-credit.pdf", "Thermal80-credit.pdf"}
for path in credit:
    with pymupdf.open(path) as pdf:
        assert len(pdf) == 1, path.name
        text = " ".join(pdf[0].get_text().split()).replace(",", "")
        for expected in ("CREDIT INVOICE", "Due date: 02 Dec 2026", "Unpaid at issue", "Credit Customer", "INR 440.00"):
            assert expected in text, (path.name, expected, text)
        assert "Cash received" not in text and "Change" not in text, (path.name, text)
        assert abs(pdf[0].rect.width * 25.4 / 72 - (80 if path.name.startswith("Thermal80") else 210)) < 1
        if path.name.startswith("Thermal80"):
            assert pdf[0].rect.height * 25.4 / 72 <= 150, path.name
        print(path.name, "credit invoice original amount, due date and customer verified")

# Bounded concurrent renderer pilot: verify each synthetic receipt's identity,
# line content, amount and page width; never inspect merchant production data.
concurrent = root / "concurrent"
for count in (1, 10, 25):
    metadata = json.loads((concurrent / f"{count:03}.json").read_text(encoding="utf-8"))
    assert metadata["count"] == count and metadata["failures"] == 0
    paths = sorted(concurrent.glob(f"{count:03}-*.pdf"))
    assert len(paths) == count, (count, len(paths))
    for i, path in enumerate(paths, 1):
        assert path.name == f"{count:03}-{i:03}.pdf", path.name
        with pymupdf.open(path) as pdf:
            text = " ".join(" ".join(page.get_text().split()) for page in pdf)
            shops = set(re.findall(r"Benchmark Shop (\d{3})\b", text))
            items = re.findall(r"Benchmark Item (\d{3})-(\d+)\b", text)
            assert shops == {f"{i:03}"}, (path.name, shops)
            assert items == [(f"{i:03}", str(n)) for n in range(1, 6)], (path.name, items)
            assert f"INR {5 * i:.2f}" in text.replace(",", ""), path.name
            assert text.count("TOTAL PAYABLE") == 1, path.name
            for page in pdf:
                width = page.rect.width * 25.4 / 72
                assert abs(width - (80 if i % 2 else 210)) < 1, (path.name, width)
    print("Concurrent renderer baseline (warm process, synthetic data):", json.dumps(metadata))
