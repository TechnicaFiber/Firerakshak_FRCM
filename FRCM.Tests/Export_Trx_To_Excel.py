import math
import os
import re
import sys
import xml.etree.ElementTree as ET
from datetime import datetime
import openpyxl
from openpyxl.styles import Alignment, Border, Font, PatternFill, Side
from openpyxl.utils import get_column_letter


ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
TRX_PATH = os.path.join(ROOT, "FRCM.Tests", "TestResults", "FRCM_Test_Results.trx")
REPORT_XLSX = os.path.join(ROOT, "FRCM.Tests", "TestResults", "FRCM_Test_Report.xlsx")
COMBINED_XLSX = os.path.join(ROOT, "FRCM_Automated_Test_Results.xlsx")
CASES_XLSX = os.path.join(ROOT, "FRCM_Automated_Test_Cases.xlsx")


def parse_duration_ms(dur_str: str) -> float:
    if not dur_str:
        return 0.0
    parts = dur_str.split(":")
    if len(parts) != 3:
        return 0.0
    hours = int(parts[0])
    minutes = int(parts[1])
    seconds = float(parts[2])
    return round(((hours * 3600) + (minutes * 60) + seconds) * 1000.0, 2)


def normalize_outcome(outcome: str) -> str:
    o = (outcome or "").strip().lower()
    if o == "passed":
        return "Pass"
    if o == "failed":
        return "Fail"
    if o in ("notexecuted", "skipped", "inconclusive"):
        return "Skipped"
    return outcome or "Unknown"


def load_test_case_metadata():
    """Load AT-01..AT-62 metadata (feature, method, steps, expected result) from FRCM_Automated_Test_Cases.xlsx."""
    lookup = {}
    by_tid = {}
    if not os.path.exists(CASES_XLSX):
        return lookup, by_tid
    wb = openpyxl.load_workbook(CASES_XLSX)
    if "Test Cases" not in wb.sheetnames:
        return lookup, by_tid
    ws = wb["Test Cases"]
    for row in range(2, ws.max_row + 1):
        tid = ws.cell(row, 1).value
        test_file = ws.cell(row, 2).value or ""
        cls_name = test_file.replace(".cs", "")
        feature = ws.cell(row, 3).value or ""
        method = ws.cell(row, 4).value or ""
        steps = ws.cell(row, 5).value or ""
        expected = ws.cell(row, 6).value or ""
        if tid and cls_name and method:
            lookup[(cls_name, method)] = tid
            by_tid[tid] = {
                "test_id": tid,
                "test_file": test_file,
                "class_name": cls_name,
                "feature": feature,
                "method_label": method,
                "steps": steps,
                "expected": expected,
            }
    return lookup, by_tid


def match_test_id(full_name: str, test_cases_lookup: dict) -> str:
    short_name = full_name.replace("FRCM.Tests.", "", 1)
    if "." not in short_name:
        return ""
    cls, rest = short_name.split(".", 1)

    if (cls, rest) in test_cases_lookup:
        return test_cases_lookup[(cls, rest)]

    if rest.startswith("ValidateChannels_InvalidChannelId_ReturnsError("):
        m = re.search(r"invalidId:\s*(-?\d+)", rest)
        if m:
            key = (cls, f"ValidateChannels_InvalidChannelId_ReturnsError (ChannelId={m.group(1)})")
            return test_cases_lookup.get(key, "")

    if rest.startswith("ValidateChannels_OutOfRangeFields_ReturnsExpectedError("):
        m_len = re.search(r"length:\s*(-?\d+)", rest)
        m_cor = re.search(r"correction:\s*(-?\d+)", rest)
        m_scn = re.search(r"scanPeriod:\s*(-?\d+)", rest)
        m_zon = re.search(r"numZones:\s*(-?\d+)", rest)
        if m_len and m_cor and m_scn and m_zon:
            l_v, c_v, s_v, z_v = int(m_len.group(1)), int(m_cor.group(1)), int(m_scn.group(1)), int(m_zon.group(1))
            candidates = []
            if l_v == 0:
                candidates.append("ValidateChannels_OutOfRangeFields (Length=0)")
            elif l_v == 100001:
                candidates.append("ValidateChannels_OutOfRangeFields (Length=100001)")
            elif c_v < 0:
                candidates.append(f"ValidateChannels_OutOfRangeFields (CorrectionLength={c_v})")
            elif c_v > l_v:
                candidates.append(f"ValidateChannels_OutOfRangeFields (CorrectionLength={c_v} > Length={l_v})")
            elif s_v in (0, 3601):
                candidates.append(f"ValidateChannels_OutOfRangeFields (ScanPeriod={s_v})")
            elif z_v in (0, 1001):
                candidates.append(f"ValidateChannels_OutOfRangeFields (NumberOfZones={z_v})")
            for cand in candidates:
                if (cls, cand) in test_cases_lookup:
                    return test_cases_lookup[(cls, cand)]

    if rest.startswith("SystemHealthFaultInfo_MapsFaultTypeCodesToReadableNames("):
        m = re.search(r"faultType:\s*(-?\d+)", rest)
        if m:
            code = m.group(1)
            for (c_cls, c_method), tid in test_cases_lookup.items():
                if c_cls == cls and c_method.startswith(f"SystemHealthFaultInfo_MapsFaultTypeCodes ({code} ->"):
                    return tid

    if rest.startswith("UserInfo_RoleName_MapsIntegerCodesCorrectly("):
        m = re.search(r"roleCode:\s*(-?\d+)", rest)
        if m:
            code = m.group(1)
            for (c_cls, c_method), tid in test_cases_lookup.items():
                if c_cls == cls and c_method.startswith(f"UserInfo_RoleName_MapsIntegerCodes ({code} ->"):
                    return tid

    return ""


def parse_trx():
    if not os.path.exists(TRX_PATH):
        raise FileNotFoundError(f"TRX file not found: {TRX_PATH}")

    tree = ET.parse(TRX_PATH)
    root = tree.getroot()
    ns_uri = root.tag.split("}")[0].strip("{")
    ns = {"t": ns_uri}

    times_el = root.find("t:Times", ns)
    run_start = times_el.attrib.get("start", "") if times_el is not None else ""
    run_finish = times_el.attrib.get("finish", "") if times_el is not None else ""

    rs = root.find("t:ResultSummary", ns)
    counters = rs.find("t:Counters", ns).attrib if rs is not None and rs.find("t:Counters", ns) is not None else {}

    lookup, meta_by_tid = load_test_case_metadata()
    results = []
    for ut in root.findall(".//t:UnitTestResult", ns):
        full_name = ut.attrib.get("testName", "")
        short_name = full_name.replace("FRCM.Tests.", "", 1)
        if "." in short_name:
            cls_name, method_name = short_name.split(".", 1)
        else:
            cls_name, method_name = "FRCM.Tests", short_name

        outcome = normalize_outcome(ut.attrib.get("outcome", ""))
        dur_ms = parse_duration_ms(ut.attrib.get("duration", ""))
        start_time = ut.attrib.get("startTime", "")
        computer = ut.attrib.get("computerName", "")

        err_msg = ""
        err_el = ut.find("t:Output/t:ErrorInfo/t:Message", ns)
        if err_el is not None and err_el.text:
            err_msg = err_el.text.strip()

        tid = match_test_id(full_name, lookup)
        meta = meta_by_tid.get(tid, {})

        if outcome == "Pass":
            observed = f"Passed ({dur_ms} ms) — Automated assertion verified actual behavior matched expected result."
        elif outcome == "Fail":
            observed = f"Failed ({dur_ms} ms) — {err_msg or 'Assertion failed (see TRX details).'}"
        else:
            observed = "Skipped — Test did not execute."

        results.append({
            "test_id": tid,
            "class_name": cls_name,
            "feature": meta.get("feature", cls_name),
            "method_name": method_name,
            "steps": meta.get("steps", f"Run {cls_name}.{method_name}"),
            "expected": meta.get("expected", "Assertion completes without errors."),
            "observed": observed,
            "full_name": full_name,
            "status": outcome,
            "duration_ms": dur_ms,
            "start_time": start_time,
            "computer": computer,
            "error": err_msg,
        })

    def sort_key(item):
        tid = item["test_id"]
        if tid.startswith("AT-") and tid[3:].isdigit():
            return (0, int(tid[3:]), item["class_name"], item["method_name"])
        return (1, 9999, item["class_name"], item["method_name"])

    results.sort(key=sort_key)
    return {
        "run_start": run_start,
        "run_finish": run_finish,
        "computer": results[0]["computer"] if results else os.environ.get("COMPUTERNAME", ""),
        "total": int(counters.get("total", len(results))),
        "passed": int(counters.get("passed", sum(1 for r in results if r["status"] == "Pass"))),
        "failed": int(counters.get("failed", sum(1 for r in results if r["status"] == "Fail"))),
        "skipped": int(counters.get("notExecuted", sum(1 for r in results if r["status"] == "Skipped"))),
        "results": results,
    }


def style_cell(cell, font=None, fill=None, alignment=None, border=None):
    if font:
        cell.font = font
    if fill:
        cell.fill = fill
    if alignment:
        cell.alignment = alignment
    if border:
        cell.border = border


def estimate_row_height(texts_and_widths, min_height=24):
    max_lines = 1
    for text, col_w in texts_and_widths:
        if not text:
            continue
        usable = max(col_w - 3, 10)
        lines = 0
        for para in str(text).split("\n"):
            lines += max(1, math.ceil(len(para) / usable))
        max_lines = max(max_lines, lines)
    return max(min_height, max_lines * 15 + 8)


def save_workbook_safely(wb, target_path):
    try:
        wb.save(target_path)
        return target_path
    except PermissionError:
        ts = datetime.now().strftime("%Y%m%d_%H%M%S")
        base, ext = os.path.splitext(target_path)
        fallback = f"{base}_{ts}{ext}"
        wb.save(fallback)
        return fallback


def build_styles():
    thin = Side(style="thin", color="CBD5E0")
    return {
        "navy_fill": PatternFill("solid", fgColor="1B365D"),
        "subhdr_fill": PatternFill("solid", fgColor="2C5282"),
        "zebra_fill": PatternFill("solid", fgColor="F7FAFC"),
        "pass_fill": PatternFill("solid", fgColor="D4EDDA"),
        "fail_fill": PatternFill("solid", fgColor="F8D7DA"),
        "skip_fill": PatternFill("solid", fgColor="FFF3CD"),
        "card_fill": PatternFill("solid", fgColor="EDF2F7"),
        "title_font": Font(name="Segoe UI", size=14, bold=True, color="FFFFFF"),
        "hdr_font": Font(name="Segoe UI", size=10, bold=True, color="FFFFFF"),
        "bold_font": Font(name="Segoe UI", size=10, bold=True, color="1A202C"),
        "body_font": Font(name="Segoe UI", size=10, color="1A202C"),
        "pass_font": Font(name="Segoe UI", size=10, bold=True, color="155724"),
        "fail_font": Font(name="Segoe UI", size=10, bold=True, color="721C24"),
        "skip_font": Font(name="Segoe UI", size=10, bold=True, color="856404"),
        "border": Border(left=thin, right=thin, top=thin, bottom=thin),
    }


def write_summary_sheet(ws_sum, data, detail_sheet_name, status_col_letter, group_col_letter, group_label, st):
    ws_sum.views.sheetView[0].showGridLines = True
    ws_sum.merge_cells("A1:E1")
    ws_sum["A1"] = "Fire Rakshak (FRCM) — Automated Test Results (Pass / Fail)"
    style_cell(ws_sum["A1"], font=st["title_font"], fill=st["navy_fill"], alignment=Alignment(horizontal="left", vertical="center", indent=1))
    ws_sum.row_dimensions[1].height = 30

    overall_pass = (data["failed"] == 0 and data["total"] > 0)
    overall_label = "PASS" if overall_pass else "FAIL"
    pass_rate = round((data["passed"] / data["total"]) * 100.0, 1) if data["total"] else 0.0
    total_ms = round(sum(r["duration_ms"] for r in data["results"]), 2)
    generated_at = datetime.now().strftime("%Y-%m-%d %H:%M:%S")
    last_row = len(data["results"]) + 1

    meta_rows = [
        ("Overall Result", overall_label),
        ("Report Generated", generated_at),
        ("Computer Name", data["computer"]),
        ("Total Tests", f"=COUNTA('{detail_sheet_name}'!A2:A{last_row})"),
        ("Passed", f"=COUNTIF('{detail_sheet_name}'!{status_col_letter}2:{status_col_letter}{last_row}, \"Pass\")"),
        ("Failed", f"=COUNTIF('{detail_sheet_name}'!{status_col_letter}2:{status_col_letter}{last_row}, \"Fail\")"),
        ("Skipped", f"=COUNTIF('{detail_sheet_name}'!{status_col_letter}2:{status_col_letter}{last_row}, \"Skipped\")"),
        ("Pass Rate (%)", f"{pass_rate}%"),
        ("Sum of Test Durations (ms)", total_ms),
    ]

    for idx, (label, val) in enumerate(meta_rows, start=3):
        c1 = ws_sum.cell(idx, 1, label)
        c2 = ws_sum.cell(idx, 2, val)
        style_cell(c1, font=st["bold_font"], fill=st["card_fill"], alignment=Alignment(vertical="center"), border=st["border"])
        if label == "Overall Result":
            style_cell(
                c2,
                font=st["pass_font"] if overall_pass else st["fail_font"],
                fill=st["pass_fill"] if overall_pass else st["fail_fill"],
                alignment=Alignment(horizontal="center", vertical="center"),
                border=st["border"],
            )
        else:
            style_cell(c2, font=st["body_font"], alignment=Alignment(horizontal="left", vertical="center"), border=st["border"])
        ws_sum.row_dimensions[idx].height = 20

    brk_start = 13
    brk_headers = [group_label, "Total", "Passed", "Failed", "Skipped"]
    for col_i, h in enumerate(brk_headers, start=1):
        c = ws_sum.cell(brk_start, col_i, h)
        style_cell(c, font=st["hdr_font"], fill=st["subhdr_fill"], alignment=Alignment(horizontal="center" if col_i > 1 else "left", vertical="center"), border=st["border"])
    ws_sum.row_dimensions[brk_start].height = 24

    key_name = "feature" if group_label == "Feature Area" else "class_name"
    seen = []
    for r in data["results"]:
        if r[key_name] not in seen:
            seen.append(r[key_name])

    for i, grp in enumerate(seen, start=brk_start + 1):
        ws_sum.cell(i, 1, grp)
        ws_sum.cell(i, 2, f"=COUNTIF('{detail_sheet_name}'!{group_col_letter}2:{group_col_letter}{last_row}, A{i})")
        ws_sum.cell(i, 3, f"=COUNTIFS('{detail_sheet_name}'!{group_col_letter}2:{group_col_letter}{last_row}, A{i}, '{detail_sheet_name}'!{status_col_letter}2:{status_col_letter}{last_row}, \"Pass\")")
        ws_sum.cell(i, 4, f"=COUNTIFS('{detail_sheet_name}'!{group_col_letter}2:{group_col_letter}{last_row}, A{i}, '{detail_sheet_name}'!{status_col_letter}2:{status_col_letter}{last_row}, \"Fail\")")
        ws_sum.cell(i, 5, f"=COUNTIFS('{detail_sheet_name}'!{group_col_letter}2:{group_col_letter}{last_row}, A{i}, '{detail_sheet_name}'!{status_col_letter}2:{status_col_letter}{last_row}, \"Skipped\")")
        for col_i in range(1, 6):
            style_cell(
                ws_sum.cell(i, col_i),
                font=st["body_font"],
                fill=st["zebra_fill"] if (i % 2 == 0) else None,
                alignment=Alignment(horizontal="center" if col_i > 1 else "left", vertical="center"),
                border=st["border"],
            )
        ws_sum.row_dimensions[i].height = 20

    ws_sum.column_dimensions["A"].width = 40
    ws_sum.column_dimensions["B"].width = 24
    ws_sum.column_dimensions["C"].width = 14
    ws_sum.column_dimensions["D"].width = 14
    ws_sum.column_dimensions["E"].width = 14


def write_combined_results_xlsx(data):
    """Create one unified Excel workbook with Automated Test, Expected Result, Observed Result, and Pass/Fail."""
    wb = openpyxl.Workbook()
    st = build_styles()

    ws_sum = wb.active
    ws_sum.title = "Summary"
    write_summary_sheet(ws_sum, data, "Automated Test Results", "G", "B", "Feature Area", st)

    ws_res = wb.create_sheet("Automated Test Results")
    ws_res.freeze_panes = "A2"
    headers = [
        "Test ID",
        "Feature Area",
        "Automated Test",
        "Test Steps",
        "Expected Result",
        "Observed Result",
        "Pass / Fail",
        "Duration (ms)",
        "Run Timestamp",
    ]
    widths = [10, 28, 48, 44, 42, 46, 13, 14, 21]

    for col_i, h in enumerate(headers, start=1):
        c = ws_res.cell(1, col_i, h)
        style_cell(
            c,
            font=st["hdr_font"],
            fill=st["navy_fill"],
            alignment=Alignment(horizontal="center" if col_i in (1, 7, 8, 9) else "left", vertical="center", wrap_text=True),
            border=st["border"],
        )
    ws_res.row_dimensions[1].height = 28
    ws_res.auto_filter.ref = f"A1:I{len(data['results']) + 1}"

    for idx, item in enumerate(data["results"], start=2):
        auto_test_name = f"{item['class_name']}.{item['method_name']}"
        row_vals = [
            item["test_id"] or f"T-{idx - 1:02d}",
            item["feature"],
            auto_test_name,
            item["steps"],
            item["expected"],
            item["observed"],
            item["status"],
            item["duration_ms"],
            item["start_time"][:19].replace("T", " ") if item["start_time"] else "",
        ]
        for col_i, v in enumerate(row_vals, start=1):
            c = ws_res.cell(idx, col_i, v)
            fill = st["zebra_fill"] if (idx % 2 == 0) else None
            font = st["body_font"]
            if col_i == 7:
                if v == "Pass":
                    fill, font = st["pass_fill"], st["pass_font"]
                elif v == "Fail":
                    fill, font = st["fail_fill"], st["fail_font"]
                else:
                    fill, font = st["skip_fill"], st["skip_font"]
            align = Alignment(
                horizontal="center" if col_i in (1, 7, 8, 9) else "left",
                vertical="center",
                wrap_text=(col_i in (2, 3, 4, 5, 6)),
            )
            style_cell(c, font=font, fill=fill, alignment=align, border=st["border"])

        ws_res.row_dimensions[idx].height = estimate_row_height([
            (auto_test_name, widths[2]),
            (item["steps"], widths[3]),
            (item["expected"], widths[4]),
            (item["observed"], widths[5]),
        ])

    for col_i, w in enumerate(widths, start=1):
        ws_res.column_dimensions[get_column_letter(col_i)].width = w

    return save_workbook_safely(wb, COMBINED_XLSX)


def write_execution_report_xlsx(data):
    """Also save the raw execution report in FRCM.Tests/TestResults/FRCM_Test_Report.xlsx."""
    wb = openpyxl.Workbook()
    st = build_styles()

    ws_sum = wb.active
    ws_sum.title = "Summary"
    write_summary_sheet(ws_sum, data, "Test Results", "E", "C", "Test Class", st)

    ws_res = wb.create_sheet("Test Results")
    ws_res.freeze_panes = "A2"
    headers = ["#", "Test ID", "Test Class", "Automated Test Method", "Result", "Duration (ms)", "Start Time", "Error / Failure Details"]
    for col_i, h in enumerate(headers, start=1):
        c = ws_res.cell(1, col_i, h)
        style_cell(c, font=st["hdr_font"], fill=st["navy_fill"], alignment=Alignment(horizontal="center" if col_i in (1, 2, 5, 6) else "left", vertical="center"), border=st["border"])
    ws_res.row_dimensions[1].height = 26
    ws_res.auto_filter.ref = f"A1:H{len(data['results']) + 1}"

    for idx, item in enumerate(data["results"], start=2):
        row_vals = [
            idx - 1,
            item["test_id"],
            item["class_name"],
            item["method_name"],
            item["status"],
            item["duration_ms"],
            item["start_time"][:19].replace("T", " ") if item["start_time"] else "",
            item["error"],
        ]
        for col_i, v in enumerate(row_vals, start=1):
            c = ws_res.cell(idx, col_i, v)
            fill = st["zebra_fill"] if (idx % 2 == 0) else None
            font = st["body_font"]
            if col_i == 5:
                if v == "Pass":
                    fill, font = st["pass_fill"], st["pass_font"]
                elif v == "Fail":
                    fill, font = st["fail_fill"], st["fail_font"]
                else:
                    fill, font = st["skip_fill"], st["skip_font"]
            align = Alignment(
                horizontal="center" if col_i in (1, 2, 5, 6) else "left",
                vertical="center",
                wrap_text=(col_i in (4, 8)),
            )
            style_cell(c, font=font, fill=fill, alignment=align, border=st["border"])
        ws_res.row_dimensions[idx].height = 22

    widths = [6, 10, 38, 62, 12, 14, 21, 48]
    for col_i, w in enumerate(widths, start=1):
        ws_res.column_dimensions[get_column_letter(col_i)].width = w

    return save_workbook_safely(wb, REPORT_XLSX)


def update_cases_workbook(data):
    if not os.path.exists(CASES_XLSX):
        return False, "FRCM_Automated_Test_Cases.xlsx not found"

    by_tid = {r["test_id"]: r for r in data["results"] if r["test_id"]}
    try:
        wb = openpyxl.load_workbook(CASES_XLSX)
        ws = wb["Test Cases"]
        st = build_styles()

        updated = 0
        for row in range(2, ws.max_row + 1):
            tid = ws.cell(row, 1).value
            if tid in by_tid:
                status = by_tid[tid]["status"]
                c = ws.cell(row, 7, status)
                if status == "Pass":
                    c.fill, c.font = st["pass_fill"], st["pass_font"]
                elif status == "Fail":
                    c.fill, c.font = st["fail_fill"], st["fail_font"]
                else:
                    c.fill, c.font = st["skip_fill"], st["skip_font"]
                updated += 1

        wb.save(CASES_XLSX)
        return True, f"Updated {updated} rows in {os.path.basename(CASES_XLSX)}"
    except PermissionError:
        return False, f"Skipped updating {os.path.basename(CASES_XLSX)} (currently open in Excel)"


def main():
    data = parse_trx()
    combined_path = write_combined_results_xlsx(data)
    report_path = write_execution_report_xlsx(data)
    _, msg = update_cases_workbook(data)
    print(f"Combined Results Excel: {combined_path} ({data['passed']}/{data['total']} Passed)")
    print(f"Execution Report Excel: {report_path}")
    print(f"Test Cases Sheet: {msg}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
