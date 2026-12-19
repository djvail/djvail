"""Generate VailITBudget.xlsx (Excel / Google Sheets compatible).

Run:  python3 build_workbook.py [output_path]

Everything in the workbook is formula driven; the only hard-coded values are
inputs (blue text on light-yellow cells) and the sample data, which you can
overwrite.
"""
import random
import sys
from datetime import date, timedelta

from openpyxl import Workbook
from openpyxl.chart import BarChart, LineChart, Reference
from openpyxl.comments import Comment
from openpyxl.formatting.rule import FormulaRule
from openpyxl.styles import Alignment, Border, Font, PatternFill, Side
from openpyxl.utils import get_column_letter as CL
from openpyxl.workbook.defined_name import DefinedName
from openpyxl.worksheet.datavalidation import DataValidation

OUT = sys.argv[1] if len(sys.argv) > 1 else "VailITBudget.xlsx"
YEAR = 2026
random.seed(2026)

# ----------------------------------------------------------------- styles
F = "Arial"
NAVY = "1F3864"
font = Font(name=F, size=10)
bold = Font(name=F, size=10, bold=True)
title_font = Font(name=F, size=16, bold=True, color=NAVY)
sub_font = Font(name=F, size=9, italic=True, color="595959")
sec_font = Font(name=F, size=11, bold=True, color=NAVY)
hdr_font = Font(name=F, size=10, bold=True, color="FFFFFF")
hdr_fill = PatternFill("solid", fgColor=NAVY)
sub_fill = PatternFill("solid", fgColor="D9E1F2")
tot_fill = PatternFill("solid", fgColor="EDEDED")
in_font = Font(name=F, size=10, color="0000FF")
in_fill = PatternFill("solid", fgColor="FFF2CC")
link_font = Font(name=F, size=10, color="008000")
thin = Side(style="thin", color="BFBFBF")
box = Border(left=thin, right=thin, top=thin, bottom=thin)
center = Alignment(horizontal="center", vertical="center", wrap_text=True)
wrap = Alignment(wrap_text=True, vertical="top")

USD = '$#,##0;($#,##0);"-"'
USD2 = '$#,##0.00;($#,##0.00);"-"'
PCT = '0.0%;(0.0%);"-"'
PCT2 = '0.00%'
MON = 'mmm yyyy'
DT = 'mm/dd/yyyy'

RED_FILL = PatternFill("solid", fgColor="F8CBAD")
AMB_FILL = PatternFill("solid", fgColor="FFE699")
GRN_FILL = PatternFill("solid", fgColor="C6EFCE")
GREY = Font(name=F, size=10, color="A6A6A6")


def put(ws, ref, value, f=font, fmt=None, fill=None, align=None, border=None):
    c = ws[ref]
    c.value = value
    c.font = f
    if fmt:
        c.number_format = fmt
    if fill:
        c.fill = fill
    if align:
        c.alignment = align
    if border:
        c.border = border
    return c


def inp(ws, ref, value, fmt=None):
    return put(ws, ref, value, in_font, fmt, in_fill, border=box)


def header_row(ws, row, col0, labels, height=30):
    for i, lab in enumerate(labels):
        put(ws, f"{CL(col0 + i)}{row}", lab, hdr_font, fill=hdr_fill, align=center, border=box)
    ws.row_dimensions[row].height = height


def chart_common(ch, title, ytitle=None, w=17, h=8):
    ch.title = title
    ch.width, ch.height = w, h
    ch.roundedCorners = False
    ch.legend.position = "b"
    ch.legend.overlay = False
    ch.x_axis.delete = False
    ch.y_axis.delete = False
    if ytitle:
        ch.y_axis.title = ytitle
    ch.y_axis.number_format = '$#,##0'
    return ch


def unsmooth(ch):
    for sr in ch.series:
        sr.smooth = False
    return ch


# ----------------------------------------------------------------- sample model
CATEGORIES = ["Housing", "Food", "Utilities", "Technology", "Lifestyle",
              "Transportation", "Debt", "Savings", "Insurance", "Health", "Other"]
TYPES = ["Expense", "Debt", "Savings"]

# name, category, type, default budget, start balance, rate, min payment, notes
ITEMS = [
    ("Housing", "Housing", "Expense", 1850, None, None, None, "Mortgage payment (PITI)"),
    ("Groceries", "Food", "Expense", 600, None, None, None, "Supermarket + warehouse club"),
    ("Utilities", "Utilities", "Expense", 250, None, None, None, "Electric, gas, water, trash"),
    ("Internet & Mobile", "Technology", "Expense", 180, None, None, None, "Home fiber + 2 mobile lines"),
    ("Software & Subscriptions", "Technology", "Expense", 120, None, None, None, "Cloud, streaming, apps, VPN"),
    ("Dining & Entertainment", "Lifestyle", "Expense", 300, None, None, None, "Restaurants, takeout, events"),
    ("Car Loan", "Debt", "Debt", 425, 18500, 0.069, 425, "60-month auto loan"),
    ("Credit Card", "Debt", "Debt", 180, 6200, 0.2299, 150, "Rewards card - revolving balance"),
    ("Student Loan", "Debt", "Debt", 260, 24000, 0.055, 260, "Federal consolidated loan"),
    ("Furniture Loan", "Debt", "Debt", 110, 3400, 0.0999, 110, "Store financing - 36 months"),
    ("Emergency Fund", "Savings", "Savings", 400, 3000, 0.040, None, "High-yield savings (APY)"),
]
ITEM_NAMES = [i[0] for i in ITEMS]
DEBTS = [i[0] for i in ITEMS if i[2] == "Debt"]

CHANGES = [  # effective date, item, new budget, reason
    (date(YEAR, 4, 1), "Groceries", 650, "Grocery prices up; ran over budget Jan-Mar"),
    (date(YEAR, 6, 1), "Software & Subscriptions", 95, "Cancelled 2 unused subscriptions"),
    (date(YEAR, 6, 1), "Utilities", 320, "Summer A/C season"),
    (date(YEAR, 7, 1), "Emergency Fund", 500, "Moved subscription savings to emergency fund"),
    (date(YEAR, 9, 1), "Credit Card", 300, "Attack 22.99% APR card first (avalanche)"),
    (date(YEAR, 10, 1), "Utilities", 250, "Back to normal after summer"),
]
AS_OF = date(YEAR, 12, 19)


def budget_for(name, month):
    b = next(i[3] for i in ITEMS if i[0] == name)
    for d, n, amt, _ in sorted(CHANGES):
        if n == name and d <= date(YEAR, month, 28):
            b = amt
    return b


def sample_entries(name):
    """Realistic-looking ledger for each sample item, Jan 1 .. As-Of date."""
    out = []
    for m in range(1, 13):
        last_day = 15 if m == 12 else 28
        bud = budget_for(name, m)

        def d(day):
            return date(YEAR, m, min(day, last_day))

        if name == "Housing":
            out.append((d(1), "Mortgage payment", 1850.00, "Auto-pay", ""))
        elif name == "Groceries":
            factor = {1: 1.12, 2: 1.08, 3: 1.10, 11: 1.12, 12: 0.75}.get(m, random.uniform(0.90, 1.04))
            target = bud * factor
            days = [3, 10, 17, 24] if m != 12 else [3, 10]
            parts = [random.uniform(0.8, 1.2) for _ in days]
            for day, p in zip(days, parts):
                out.append((d(day), random.choice(["Supermarket", "Warehouse club", "Farmers market", "Supermarket"]),
                            round(target * p / sum(parts), 2), "Debit card", ""))
        elif name == "Utilities":
            seasonal = {1: 290, 2: 275, 3: 240, 4: 210, 5: 225, 6: 330, 7: 365, 8: 355,
                        9: 290, 10: 230, 11: 245, 12: 150}[m]
            out.append((d(8), "Electric", round(seasonal * 0.62, 2), "Auto-pay", ""))
            out.append((d(12), "Gas & water", round(seasonal * 0.38, 2), "Auto-pay", ""))
        elif name == "Internet & Mobile":
            out.append((d(5), "Home fiber internet", 79.99, "Credit card", ""))
            mob = 104.50 if m < 8 else 89.50
            out.append((d(20) if m != 12 else d(14), "Mobile plan (2 lines)", mob, "Credit card",
                        "Switched plan" if m == 8 else ""))
        elif name == "Software & Subscriptions":
            subs = [("Cloud storage", 9.99), ("Video streaming", 22.99), ("Music streaming", 16.99),
                    ("Password manager", 4.99), ("VPN", 12.99), ("Office suite", 9.99)]
            if m < 6:
                subs += [("Second video service", 17.99), ("Fitness app", 14.99), ("Photo editor", 11.99)]
            for k, (desc, amt) in enumerate(subs):
                out.append((d(2 + 2 * k), desc, amt, "Credit card", ""))
        elif name == "Dining & Entertainment":
            n = random.randint(4, 7) if m != 12 else 3
            factor = {2: 1.22, 5: 1.10, 7: 1.30, 8: 1.15, 10: 1.12, 11: 1.18, 12: 0.80}.get(m, random.uniform(0.95, 1.08))
            parts = [random.uniform(0.5, 1.5) for _ in range(n)]
            for k, p in enumerate(parts):
                out.append((d(2 + k * 4), random.choice(["Restaurant", "Takeout", "Movie night", "Coffee shop",
                                                         "Concert tickets", "Brunch"]),
                            round(bud * factor * p / sum(parts), 2), "Credit card", ""))
        elif name in ("Car Loan", "Student Loan", "Furniture Loan"):
            out.append((d(5) if name == "Car Loan" else d(15), "Monthly payment", float(bud), "Auto-pay", ""))
        elif name == "Credit Card":
            amt = float(bud) + (250.0 if m == 3 else 0.0)
            out.append((d(10), "Card payment", amt, "Bank transfer", "Tax refund applied" if m == 3 else ""))
        elif name == "Emergency Fund":
            out.append((d(1), "Automatic transfer", float(bud), "Bank transfer", ""))
    return [e for e in out if e[0] <= AS_OF]


# ----------------------------------------------------------------- workbook
wb = Workbook()
ws_help = wb.active
ws_help.title = "How To Use"
ws_setup = wb.create_sheet("Setup")
ws_master = wb.create_sheet("Master")
ws_dash = wb.create_sheet("Dashboard")
ws_rec = wb.create_sheet("Recommendations")
ws_debt = wb.create_sheet("Debt Payoff")
ws_log = wb.create_sheet("Change Log")
item_sheets = [wb.create_sheet(n) for n in ITEM_NAMES]
ws_tpl = wb.create_sheet("Item Template")
ws_calc = wb.create_sheet("Payoff Calc")

for ws in wb.worksheets:
    ws.sheet_view.showGridLines = False

tab_colors = {"How To Use": "7F7F7F", "Setup": "7F7F7F", "Master": NAVY, "Dashboard": "2E75B6",
              "Recommendations": "548235", "Debt Payoff": "C00000", "Change Log": "BF8F00",
              "Item Template": "A6A6A6", "Payoff Calc": "A6A6A6"}
for ws in wb.worksheets:
    ws.sheet_properties.tabColor = tab_colors.get(ws.title, "8EA9DB")


def dn(name, ref):
    wb.defined_names[name] = DefinedName(name, attr_text=ref)


# ================================================================= SETUP
s = ws_setup
put(s, "A1", "Setup & Settings", title_font)
put(s, "A2", "Blue cells on yellow are inputs. Everything else is calculated.", sub_font)
put(s, "A3", "SETTINGS", sec_font)
settings = [
    ("Budget Year", YEAR, "0", "First calendar year of the 12-month budget."),
    ("Start Month (1-12)", 1, "0", "1 = January (calendar year). Use e.g. 7 for a July-June fiscal year."),
    ("As-Of Date", "=TODAY()", DT, "Defaults to today. Type a fixed date to review the budget as of a past date."),
    ("Monthly Take-Home Income", 7800, USD, "Sample value - replace with your net monthly income."),
    ("Emergency Fund Target (months of expenses)", 3, "0", "Common guidance is 3-6 months of essential expenses."),
    ("Over-Budget Alert Threshold", 0.10, PCT, "An expense is flagged 'Over' when actual exceeds budget by more than this."),
    ("Months Elapsed (calc)", None, "0", "Number of budget months that have started as of the As-Of date."),
]
for i, (lab, val, fmt, note) in enumerate(settings):
    r = 4 + i
    put(s, f"A{r}", lab, bold, border=box)
    if val is None:
        put(s, f"B{r}", "=SUMPRODUCT((DATE(BudgetYear,StartMonth+ROW($1:$12)-1,1)<=AsOfDate)*1)", font, fmt, border=box)
    else:
        inp(s, f"B{r}", val, fmt)
    put(s, f"C{r}", note, sub_font)
dn("BudgetYear", "Setup!$B$4")
dn("StartMonth", "Setup!$B$5")
dn("AsOfDate", "Setup!$B$6")
dn("Income", "Setup!$B$7")
dn("EFMonths", "Setup!$B$8")
dn("OverThreshold", "Setup!$B$9")
dn("MonthsElapsed", "Setup!$B$10")

put(s, "A13", "CATEGORIES (edit / add below)", sec_font)
header_row(s, 14, 1, ["Category"])
for i in range(20):
    c = inp(s, f"A{15 + i}", CATEGORIES[i] if i < len(CATEGORIES) else None)
dn("Categories", "Setup!$A$15:$A$34")
put(s, "C13", "ITEM TYPES (fixed)", sec_font)
header_row(s, 14, 3, ["Type", "How it is treated"])
type_notes = ["Spending. Over budget = bad (red). Balance not tracked.",
              "Loan/card. Budget = planned payment. Interest accrues monthly on the balance; payments reduce it.",
              "Savings/investment. Budget = planned contribution. Interest (APY) is earned; contributions grow the balance."]
for i, t in enumerate(TYPES):
    put(s, f"C{15 + i}", t, bold, border=box)
    put(s, f"D{15 + i}", type_notes[i], font, align=wrap, border=box)
dn("Types", "Setup!$C$15:$C$17")
s.column_dimensions["A"].width = 42
s.column_dimensions["B"].width = 16
s.column_dimensions["C"].width = 16
s.column_dimensions["D"].width = 80


# ================================================================= ITEM TABS
ITEM_FIRST, ITEM_LAST = 17, 28          # monthly rows
ENTRY_FIRST, ENTRY_LAST = 33, 532       # entry log rows
CHG = "'Change Log'"


def build_item_sheet(ws, item):
    name, cat, typ, bud, bal, rate, minp, notes = item if item else ("New Item", "Other", "Expense", 0, None, None, None, "")
    put(ws, "A1", f'="Budget Item:  "&B4', title_font)
    put(ws, "A2", "Blue/yellow cells are inputs. Log every transaction in the ENTRY LOG (row 33+). "
                  "Change the budget over time on the Change Log tab - never overwrite history here.", sub_font)
    put(ws, "A3", "ITEM SETTINGS", sec_font)
    put(ws, "D3", "SUMMARY (as of Setup As-Of Date)", sec_font)
    labels = ["Item Name (= tab name)", "Category", "Type", "Starting Monthly Budget",
              "Starting Balance", "Interest Rate (APR / APY)", "Minimum Payment", "Notes"]
    vals = [name, cat, typ, bud, bal, rate, minp, notes]
    fmts = [None, None, None, USD2, USD2, PCT2, USD2, None]
    for i, (lab, v, f_) in enumerate(zip(labels, vals, fmts)):
        put(ws, f"A{4 + i}", lab, bold, border=box)
        inp(ws, f"B{4 + i}", v, f_)
    ws["B4"].comment = Comment("Must match this tab's name exactly and the name used on Master and Change Log.", "VailIT")
    ws["B7"].comment = Comment("Budget in effect before any Change Log entry. Later changes go on the Change Log tab.", "VailIT")
    ws["B8"].comment = Comment("Debt: amount owed at the start of the budget year. Savings: balance at start. Leave blank for expenses.", "VailIT")
    ws["B9"].comment = Comment("Annual rate as a percent, e.g. 22.99%. Debt = APR charged; Savings = APY earned.", "VailIT")

    dv_t = DataValidation(type="list", formula1="=Types", allow_blank=False)
    dv_c = DataValidation(type="list", formula1="=Categories", allow_blank=True)
    ws.add_data_validation(dv_t)
    ws.add_data_validation(dv_c)
    dv_t.add("B6")
    dv_c.add("B5")

    A = f"$A${ITEM_FIRST}:$A${ITEM_LAST}"
    stats = [
        ("Current Monthly Budget", f"=IFERROR(INDEX($B${ITEM_FIRST}:$B${ITEM_LAST},MATCH(AsOfDate,{A},1)),$B$7)", USD2),
        ("Budget to Date", f"=SUMIFS($B${ITEM_FIRST}:$B${ITEM_LAST},{A},\"<=\"&AsOfDate)", USD),
        ("Actual to Date", f"=SUMIFS($C${ITEM_FIRST}:$C${ITEM_LAST},{A},\"<=\"&AsOfDate)", USD),
        ("Variance to Date (Budget - Actual)", "=E5-E6", USD),
        ("% of Budget Used", "=IF(E5=0,0,E6/E5)", PCT),
        ("Months Over Budget", f"=SUMPRODUCT(({A}<=AsOfDate)*($C${ITEM_FIRST}:$C${ITEM_LAST}>$B${ITEM_FIRST}:$B${ITEM_LAST}))", "0"),
        ("Current Balance", f"=IF($B$6=\"Expense\",\"n/a\",IFERROR(INDEX($J${ITEM_FIRST}:$J${ITEM_LAST},MATCH(AsOfDate,{A},1)),N($B$8)))", USD2),
        ("Interest to Date (paid / earned)", f"=SUMIFS($I${ITEM_FIRST}:$I${ITEM_LAST},{A},\"<=\"&AsOfDate)", USD2),
        ("Months to Payoff (current budget)", "=IF($B$6<>\"Debt\",\"n/a\",IF(N(E10)<=0,0,IFERROR(ROUNDUP(NPER(N($B$9)/12,-E4,E10),0),\"Never - raise payment\")))", "0"),
        ("Est. Interest Remaining", "=IF(ISNUMBER(E12),IF(E12=0,0,E4*NPER(N($B$9)/12,-E4,E10)-E10),\"n/a\")", USD2),
    ]
    for i, (lab, fml, f_) in enumerate(stats):
        put(ws, f"D{4 + i}", lab, bold, border=box)
        put(ws, f"E{4 + i}", fml, font, f_, border=box, align=Alignment(horizontal="right"))

    put(ws, "A15", "MONTHLY DETAIL", sec_font)
    header_row(ws, 16, 1, ["Month", "Budget", "Actual", "Variance\n(Budget-Actual)", "% Used",
                           "Cumulative\nBudget", "Cumulative\nActual", "Payment Applied\n(actual or planned)",
                           "Interest", "Ending Balance", "Status", "Budget Change\nvs Prior Month", "Latest Change\nDate (calc)"])
    for m in range(12):
        r = ITEM_FIRST + m
        put(ws, f"A{r}", f"=DATE(BudgetYear,StartMonth+{m},1)", bold, MON, border=box)
        put(ws, f"M{r}", f"=_xlfn.MAXIFS({CHG}!$A$5:$A$504,{CHG}!$B$5:$B$504,$B$4,{CHG}!$A$5:$A$504,\"<=\"&EOMONTH(A{r},0))",
            GREY, 'mm/dd/yyyy;;""', border=box)
        put(ws, f"B{r}", f"=IF(M{r}=0,$B$7,SUMIFS({CHG}!$D$5:$D$504,{CHG}!$B$5:$B$504,$B$4,{CHG}!$A$5:$A$504,M{r}))",
            font, USD2, border=box)
        put(ws, f"C{r}", f"=SUMIFS($C${ENTRY_FIRST}:$C${ENTRY_LAST},$A${ENTRY_FIRST}:$A${ENTRY_LAST},\">=\"&A{r},"
                         f"$A${ENTRY_FIRST}:$A${ENTRY_LAST},\"<\"&EDATE(A{r},1))", font, USD2, border=box)
        put(ws, f"D{r}", f"=B{r}-C{r}", font, USD2, border=box)
        put(ws, f"E{r}", f"=IF(B{r}=0,0,C{r}/B{r})", font, PCT, border=box)
        put(ws, f"F{r}", f"=SUM($B${ITEM_FIRST}:B{r})", font, USD, border=box)
        put(ws, f"G{r}", f"=SUM($C${ITEM_FIRST}:C{r})", font, USD, border=box)
        put(ws, f"H{r}", f"=IF(C{r}<>0,C{r},IF(A{r}>AsOfDate,B{r},0))", font, USD2, border=box)
        prev = "N($B$8)" if m == 0 else f"N(J{r - 1})"
        put(ws, f"I{r}", f"=IF($B$6=\"Expense\",0,ROUND({prev}*N($B$9)/12,2))", font, USD2, border=box)
        put(ws, f"J{r}", f"=IF($B$6=\"Expense\",\"\",IF($B$6=\"Debt\",MAX(0,{prev}+I{r}-H{r}),{prev}+I{r}+H{r}))",
            font, USD2, border=box)
        put(ws, f"K{r}", f"=IF(AND(C{r}=0,A{r}>AsOfDate),\"Planned\",IF($B$6=\"Expense\","
                         f"IF(C{r}>B{r}*(1+OverThreshold),\"Over\",IF(C{r}>B{r},\"Slightly over\",\"On track\")),"
                         f"IF(C{r}<B{r},\"Under plan\",IF($B$6=\"Debt\",IF(J{r}=0,\"Paid off!\",\"On track\"),\"On track\"))))",
            font, border=box, align=Alignment(horizontal="center"))
        put(ws, f"L{r}", "" if m == 0 else f"=B{r}-B{r - 1}", font, '+$#,##0.00;-$#,##0.00;"-"', border=box)
    t = ITEM_LAST + 1
    put(ws, f"A{t}", "Year Total", bold, fill=tot_fill, border=box)
    for col in "BCD":
        put(ws, f"{col}{t}", f"=SUM({col}{ITEM_FIRST}:{col}{ITEM_LAST})", bold, USD, tot_fill, border=box)
    put(ws, f"E{t}", f"=IF(B{t}=0,0,C{t}/B{t})", bold, PCT, tot_fill, border=box)
    put(ws, f"I{t}", f"=SUM(I{ITEM_FIRST}:I{ITEM_LAST})", bold, USD2, tot_fill, border=box)
    put(ws, f"J{t}", f"=J{ITEM_LAST}", bold, USD2, tot_fill, border=box)
    for col in "FGHKLM":
        put(ws, f"{col}{t}", None, bold, fill=tot_fill, border=box)

    rng = f"K{ITEM_FIRST}:K{ITEM_LAST}"
    ws.conditional_formatting.add(rng, FormulaRule(formula=[f'LEFT(K{ITEM_FIRST},4)="Over"'], fill=RED_FILL))
    ws.conditional_formatting.add(rng, FormulaRule(formula=[f'OR(K{ITEM_FIRST}="Slightly over",K{ITEM_FIRST}="Under plan")'], fill=AMB_FILL))
    ws.conditional_formatting.add(rng, FormulaRule(formula=[f'OR(K{ITEM_FIRST}="On track",K{ITEM_FIRST}="Paid off!")'], fill=GRN_FILL))

    put(ws, "A31", "ENTRY LOG  (one row per transaction / payment / deposit - add rows anywhere in the block, any order)", sec_font)
    header_row(ws, 32, 1, ["Date", "Description", "Amount", "Paid With / Account", "Notes"], height=20)
    entries = sample_entries(name) if item else []
    for i in range(ENTRY_LAST - ENTRY_FIRST + 1):
        r = ENTRY_FIRST + i
        e = entries[i] if i < len(entries) else (None,) * 5
        inp(ws, f"A{r}", e[0], DT)
        inp(ws, f"B{r}", e[1])
        inp(ws, f"C{r}", e[2], USD2)
        inp(ws, f"D{r}", e[3])
        inp(ws, f"E{r}", e[4])
    for col, w in zip("ABCDEFGHIJKLM", [24, 22, 14, 30, 16, 13, 13, 17, 12, 15, 13, 15, 13]):
        ws.column_dimensions[col].width = w
    ws.column_dimensions["M"].hidden = False
    ws.freeze_panes = "A17"

    # --- charts
    cats = Reference(ws, min_col=1, min_row=ITEM_FIRST, max_row=ITEM_LAST)
    bar = BarChart()
    bar.type = "col"
    bar.grouping = "clustered"
    bar.add_data(Reference(ws, min_col=2, min_row=16, max_row=ITEM_LAST), titles_from_data=True)
    bar.add_data(Reference(ws, min_col=3, min_row=16, max_row=ITEM_LAST), titles_from_data=True)
    bar.set_categories(cats)
    chart_common(bar, "Budget vs Actual by Month", "$")
    bar.x_axis.number_format = "mmm"
    bar.series[0].graphicalProperties.solidFill = "A9C4EB"
    bar.series[1].graphicalProperties.solidFill = NAVY
    for sub in [bar] + list(getattr(bar, "_charts", [])):
        unsmooth(sub)
    ws.add_chart(bar, "O3")

    cum = LineChart()
    cum.add_data(Reference(ws, min_col=6, min_row=16, max_row=ITEM_LAST), titles_from_data=True)
    cum.add_data(Reference(ws, min_col=7, min_row=16, max_row=ITEM_LAST), titles_from_data=True)
    cum.set_categories(cats)
    chart_common(cum, "Cumulative Budget vs Actual (overlay)", "$")
    cum.x_axis.number_format = "mmm"
    cum.series[0].graphicalProperties.line.solidFill = "A9C4EB"
    cum.series[0].graphicalProperties.line.dashStyle = "dash"
    cum.series[1].graphicalProperties.line.solidFill = NAVY
    unsmooth(cum)
    ws.add_chart(cum, "O20")
    if typ != "Expense" or item is None:
        ln = LineChart()
        ln.add_data(Reference(ws, min_col=10, min_row=16, max_row=ITEM_LAST), titles_from_data=True)
        ln.set_categories(cats)
        chart_common(ln, "Balance Owed Over Time" if typ == "Debt" else "Savings Balance Over Time" if item else "Balance Over Time (debt / savings items)", "$")
        ln.x_axis.number_format = "mmm"
        ln.series[0].graphicalProperties.line.solidFill = "C00000" if typ == "Debt" else "548235"
        ln.series[0].graphicalProperties.line.width = 28000
        ln.legend = None
        unsmooth(ln)
        ws.add_chart(ln, "O37")


for ws, it in zip(item_sheets, ITEMS):
    build_item_sheet(ws, it)
build_item_sheet(ws_tpl, None)
ws_tpl["A2"].value = ("TEMPLATE - Right-click this tab > Move or Copy > Create a copy. Rename the copy to your item name, "
                      "set B4 to the same name, fill in settings, then type the name into the next empty row on Master (column A).")
ws_tpl["A2"].font = Font(name=F, size=10, bold=True, color="C00000")


# ================================================================= CHANGE LOG
lg = ws_log
put(lg, "A1", "Budget Change Log", title_font)
put(lg, "A2", "Every budget change goes here with its effective date. Item tabs and Master pick up the new amount "
              "from that month forward, so history is never lost. Previous budget and change are calculated.", sub_font)
header_row(lg, 4, 1, ["Effective Date", "Item", "Previous Budget\n(calc)", "New Monthly Budget",
                      "Change $\n(calc)", "Change %\n(calc)", "Reason / Notes"])
dv_item = DataValidation(type="list", formula1="=Master!$A$6:$A$30", allow_blank=True)
lg.add_data_validation(dv_item)
dv_item.add("B5:B504")
chg_sorted = sorted(CHANGES)
for i in range(500):
    r = 5 + i
    ch = chg_sorted[i] if i < len(chg_sorted) else (None,) * 4
    inp(lg, f"A{r}", ch[0], DT)
    inp(lg, f"B{r}", ch[1])
    inp(lg, f"D{r}", ch[2], USD2)
    inp(lg, f"G{r}", ch[3])
    pd = f"_xlfn.MAXIFS($A$5:$A$504,$B$5:$B$504,B{r},$A$5:$A$504,\"<\"&A{r})"
    put(lg, f"C{r}", f"=IF(OR(A{r}=\"\",B{r}=\"\"),\"\",IFERROR(IF({pd}=0,INDIRECT(\"'\"&B{r}&\"'!B7\"),"
                     f"SUMIFS($D$5:$D$504,$B$5:$B$504,B{r},$A$5:$A$504,{pd})),\"\"))", font, USD2, border=box)
    put(lg, f"E{r}", f"=IF(OR(C{r}=\"\",D{r}=\"\"),\"\",D{r}-C{r})", font, '+$#,##0.00;-$#,##0.00;"-"', border=box)
    put(lg, f"F{r}", f"=IF(OR(C{r}=\"\",D{r}=\"\",N(C{r})=0),\"\",E{r}/C{r})", font, '+0.0%;-0.0%;"-"', border=box)
for col, w in zip("ABCDEFG", [15, 28, 16, 18, 13, 12, 60]):
    lg.column_dimensions[col].width = w
lg.freeze_panes = "A5"


# ================================================================= MASTER
m_ = ws_master
put(m_, "A1", "VailIT Budget - Master (monthly side by side)", title_font)
put(m_, "A2", '="Budget year starting "&TEXT(DATE(BudgetYear,StartMonth,1),"mmmm yyyy")&"   |   As of "&TEXT(AsOfDate,"mm/dd/yyyy")'
              '&"   |   Type an item TAB NAME in column A to add it - all numbers pull from that tab."', sub_font)
MR0, MR1 = 6, 30
MTOT = MR1 + 1
header_row(m_, 4, 1, ["Item (tab name)", "Category", "Type"])
for c in (1, 2, 3):
    m_.merge_cells(start_row=4, start_column=c, end_row=5, end_column=c)
month_cols = []  # (budget col idx, actual, var)
for mi in range(12):
    c0 = 4 + mi * 3
    month_cols.append((c0, c0 + 1, c0 + 2))
    put(m_, f"{CL(c0)}4", f"=DATE(BudgetYear,StartMonth+{mi},1)", hdr_font, MON, hdr_fill, center, box)
    m_.merge_cells(start_row=4, start_column=c0, end_row=4, end_column=c0 + 2)
    for k, lab in enumerate(["Budget", "Actual", "Var"]):
        put(m_, f"{CL(c0 + k)}5", lab, bold, fill=sub_fill, align=center, border=box)
SUMC = 4 + 36
sum_labels = ["Annual Budget", "Budget to Date", "Actual to Date", "Variance to Date", "% Used",
              "Months Over", "Current Balance", "Current Monthly Budget", "Overspend Rank (calc)", "Underspend Rank (calc)"]
for k, lab in enumerate(sum_labels):
    put(m_, f"{CL(SUMC + k)}4", lab, hdr_font, fill=hdr_fill, align=center, border=box)
    m_.merge_cells(start_row=4, start_column=SUMC + k, end_row=5, end_column=SUMC + k)
m_.row_dimensions[4].height = 30
ANN, BTD, ATD, VTD, PU, MO, CB, CMB, RK1, RK2 = [CL(SUMC + k) for k in range(10)]

dv_t = DataValidation(type="list", formula1="=Types")
for i in range(MR1 - MR0 + 1):
    r = MR0 + i
    inp(m_, f"A{r}", ITEM_NAMES[i] if i < len(ITEM_NAMES) else None)
    ind = lambda cell: f"INDIRECT(\"'\"&$A{r}&\"'!{cell}\")"
    put(m_, f"B{r}", f"=IF($A{r}=\"\",\"\",IFERROR({ind('B5')},\"Tab not found\"))", link_font, border=box)
    put(m_, f"C{r}", f"=IF($A{r}=\"\",\"\",IFERROR({ind('B6')},\"\"))", link_font, border=box)
    for mi, (cb, ca, cv) in enumerate(month_cols):
        rr = ITEM_FIRST + mi
        put(m_, f"{CL(cb)}{r}", f"=IF($A{r}=\"\",\"\",IFERROR({ind(f'B{rr}')},0))", link_font, USD, border=box)
        put(m_, f"{CL(ca)}{r}", f"=IF($A{r}=\"\",\"\",IFERROR({ind(f'C{rr}')},0))", link_font, USD, border=box)
        put(m_, f"{CL(cv)}{r}", f"=IF($A{r}=\"\",\"\",{CL(cb)}{r}-{CL(ca)}{r})", font, USD, border=box)
    put(m_, f"{ANN}{r}", f"=IF($A{r}=\"\",\"\",SUM(" + ",".join(f"{CL(cb)}{r}" for cb, _, _ in month_cols) + "))",
        bold, USD, border=box)
    put(m_, f"{BTD}{r}", f"=IF($A{r}=\"\",\"\",IFERROR({ind('E5')},0))", link_font, USD, border=box)
    put(m_, f"{ATD}{r}", f"=IF($A{r}=\"\",\"\",IFERROR({ind('E6')},0))", link_font, USD, border=box)
    put(m_, f"{VTD}{r}", f"=IF($A{r}=\"\",\"\",{BTD}{r}-{ATD}{r})", bold, USD, border=box)
    put(m_, f"{PU}{r}", f"=IF($A{r}=\"\",\"\",IF(N({BTD}{r})=0,0,{ATD}{r}/{BTD}{r}))", font, PCT, border=box)
    put(m_, f"{MO}{r}", f"=IF($A{r}=\"\",\"\",IFERROR({ind('E9')},0))", link_font, "0", border=box)
    put(m_, f"{CB}{r}", f"=IF($A{r}=\"\",\"\",IFERROR({ind('E10')},\"\"))", link_font, USD, border=box)
    put(m_, f"{CMB}{r}", f"=IF($A{r}=\"\",\"\",IFERROR({ind('E4')},0))", link_font, USD, border=box)
    put(m_, f"{RK1}{r}", f"=IF(AND($A{r}<>\"\",$C{r}=\"Expense\"),N({ATD}{r})-N({BTD}{r})+ROW()/1000000,-1000000000)",
        GREY, "0.00", border=box)
    put(m_, f"{RK2}{r}", f"=IF(AND($A{r}<>\"\",$C{r}=\"Expense\"),N({BTD}{r})-N({ATD}{r})+ROW()/1000000,-1000000000)",
        GREY, "0.00", border=box)

put(m_, f"A{MTOT}", "TOTAL - all items", bold, fill=tot_fill, border=box)
put(m_, f"B{MTOT}", None, bold, fill=tot_fill, border=box)
put(m_, f"C{MTOT}", None, bold, fill=tot_fill, border=box)
for c in range(4, SUMC + 8):
    col = CL(c)
    if col == PU:
        put(m_, f"{col}{MTOT}", f"=IF(N({BTD}{MTOT})=0,0,{ATD}{MTOT}/{BTD}{MTOT})", bold, PCT, tot_fill, border=box)
    elif col in (MO,):
        put(m_, f"{col}{MTOT}", f"=SUM({col}{MR0}:{col}{MR1})", bold, "0", tot_fill, border=box)
    else:
        put(m_, f"{col}{MTOT}", f"=SUM({col}{MR0}:{col}{MR1})", bold, USD, tot_fill, border=box)
for k, typ in enumerate(TYPES):
    r = MTOT + 1 + k
    put(m_, f"A{r}", f"Subtotal - {typ}", bold, fill=sub_fill, border=box)
    put(m_, f"B{r}", None, fill=sub_fill, border=box)
    put(m_, f"C{r}", typ, bold, fill=sub_fill, border=box)
    for c in range(4, SUMC + 8):
        col = CL(c)
        if col == PU:
            put(m_, f"{col}{r}", f"=IF(N({BTD}{r})=0,0,{ATD}{r}/{BTD}{r})", bold, PCT, sub_fill, border=box)
        else:
            put(m_, f"{col}{r}", f"=SUMIF($C${MR0}:$C${MR1},$C{r},{col}{MR0}:{col}{MR1})", bold,
                "0" if col == MO else USD, sub_fill, border=box)
TYPE_ROW = {t: MTOT + 1 + k for k, t in enumerate(TYPES)}

last_data_col = CL(SUMC + 7)
for cb, ca, cv in month_cols:
    v = CL(cv)
    rng = f"{v}{MR0}:{v}{MR1}"
    m_.conditional_formatting.add(rng, FormulaRule(formula=[f'AND($C{MR0}="Expense",N({v}{MR0})<0)'], fill=RED_FILL))
    m_.conditional_formatting.add(rng, FormulaRule(
        formula=[f'AND($C{MR0}<>"Expense",$C{MR0}<>"",N({v}{MR0})>0.005,{CL(cb)}$4<=AsOfDate)'], fill=AMB_FILL))
rng = f"{VTD}{MR0}:{VTD}{MR1}"
m_.conditional_formatting.add(rng, FormulaRule(formula=[f'AND($C{MR0}="Expense",N({VTD}{MR0})<0)'], fill=RED_FILL))
m_.conditional_formatting.add(rng, FormulaRule(formula=[f'AND($C{MR0}="Expense",N({VTD}{MR0})>=0)'], fill=GRN_FILL))
# grey-out future months
for cb, ca, cv in month_cols:
    rng = f"{CL(cb)}{MR0}:{CL(cv)}{MR1}"
    m_.conditional_formatting.add(rng, FormulaRule(formula=[f'{CL(cb)}$4>AsOfDate'], font=Font(color="A6A6A6", italic=True)))

m_.column_dimensions["A"].width = 26
m_.column_dimensions["B"].width = 13
m_.column_dimensions["C"].width = 9
for c in range(4, SUMC):
    m_.column_dimensions[CL(c)].width = 9.5
for c in range(SUMC, SUMC + 10):
    m_.column_dimensions[CL(c)].width = 12.5
m_.column_dimensions[RK1].hidden = True
m_.column_dimensions[RK2].hidden = True
m_.freeze_panes = "D6"
put(m_, f"A{MTOT + 6}", "Legend:  red = expense over budget   |   amber = debt/savings paid less than planned   |   "
                        "grey italic = future month (planned)   |   green text = pulled from the item tab", sub_font)


# ================================================================= DEBT PAYOFF
d_ = ws_debt
put(d_, "A1", "Debt Payoff Planner", title_font)
put(d_, "A2", "Compares paying minimums vs. your current plan vs. Avalanche (highest APR first) and Snowball (smallest "
              "balance first). In both strategies, each paid-off debt's payment rolls to the next target.", sub_font)
put(d_, "A4", "Extra Monthly Payment toward debt", bold, border=box)
inp(d_, "B4", 200, USD)
put(d_, "C4", "<- try different amounts and watch the payoff dates and interest saved change", sub_font)
DR0, DR1 = 8, 13
put(d_, "A6", "DEBTS  (type an item tab name in column A; balances, rates and payments pull from that tab)", sec_font)
header_row(d_, 7, 1, ["Debt (tab name)", "Current\nBalance", "APR", "Minimum\nPayment", "Planned\nPayment",
                      "Monthly\nInterest Now", "Months\n(minimum)", "Interest\n(minimum)", "Months\n(current plan)",
                      "Interest\n(current plan)", "Avalanche\nOrder", "Snowball\nOrder", "Payoff Month\nAvalanche",
                      "Payoff Date\nAvalanche", "Payoff Month\nSnowball", "Payoff Date\nSnowball"], height=42)
START = "DATE(YEAR(AsOfDate),MONTH(AsOfDate),1)"
for i in range(DR1 - DR0 + 1):
    r = DR0 + i
    inp(d_, f"A{r}", DEBTS[i] if i < len(DEBTS) else None)
    ind = lambda cell: f"INDIRECT(\"'\"&$A{r}&\"'!{cell}\")"
    E = lambda f_: f"=IF($A{r}=\"\",\"\",{f_})"
    put(d_, f"B{r}", E(f"IFERROR(N({ind('E10')}),0)"), link_font, USD2, border=box)
    put(d_, f"C{r}", E(f"IFERROR(N({ind('B9')}),0)"), link_font, PCT2, border=box)
    put(d_, f"D{r}", E(f"IFERROR(N({ind('B10')}),0)"), link_font, USD2, border=box)
    put(d_, f"E{r}", E(f"IFERROR(MAX(N({ind('E4')}),D{r}),0)"), link_font, USD2, border=box)
    put(d_, f"F{r}", E(f"B{r}*C{r}/12"), font, USD2, border=box)
    put(d_, f"G{r}", E(f"IF(B{r}<=0,0,IFERROR(ROUNDUP(NPER(C{r}/12,-D{r},B{r}),0),\"Never\"))"), font, "0", border=box)
    put(d_, f"H{r}", E(f"IF(ISNUMBER(G{r}),IF(G{r}=0,0,D{r}*NPER(C{r}/12,-D{r},B{r})-B{r}),\"Never\")"), font, USD, border=box)
    put(d_, f"I{r}", E(f"IF(B{r}<=0,0,IFERROR(ROUNDUP(NPER(C{r}/12,-E{r},B{r}),0),\"Never\"))"), font, "0", border=box)
    put(d_, f"J{r}", E(f"IF(ISNUMBER(I{r}),IF(I{r}=0,0,E{r}*NPER(C{r}/12,-E{r},B{r})-B{r}),\"Never\")"), font, USD, border=box)
    put(d_, f"K{r}", E(f"COUNTIFS($C${DR0}:$C${DR1},\">\"&C{r},$A${DR0}:$A${DR1},\"<>\")+COUNTIFS($C${DR0}:C{r},C{r},$A${DR0}:A{r},\"<>\")"),
        bold, "0", border=box, align=Alignment(horizontal="center"))
    put(d_, f"L{r}", E(f"COUNTIFS($B${DR0}:$B${DR1},\"<\"&B{r},$A${DR0}:$A${DR1},\"<>\")+COUNTIFS($B${DR0}:B{r},B{r},$A${DR0}:A{r},\"<>\")"),
        bold, "0", border=box, align=Alignment(horizontal="center"))
    put(d_, f"M{r}", E(f"INDEX('Payoff Calc'!$G$4:$G$9,K{r})"), font, "0", border=box)
    put(d_, f"N{r}", E(f"IF(ISNUMBER(M{r}),EDATE({START},M{r}),\"Never\")"), font, MON, border=box)
    put(d_, f"O{r}", E(f"INDEX('Payoff Calc'!$AE$4:$AE$9,L{r})"), font, "0", border=box)
    put(d_, f"P{r}", E(f"IF(ISNUMBER(O{r}),EDATE({START},O{r}),\"Never\")"), font, MON, border=box)
tr = DR1 + 1
put(d_, f"A{tr}", "TOTAL", bold, fill=tot_fill, border=box)
for col, f_ in zip("BCDEFGHIJ", [USD2, None, USD2, USD2, USD2, None, USD, None, USD]):
    if f_:
        put(d_, f"{col}{tr}", f"=SUM({col}{DR0}:{col}{DR1})", bold, f_, tot_fill, border=box)
    else:
        put(d_, f"{col}{tr}", None, bold, fill=tot_fill, border=box)
for col in "KLMNOP":
    put(d_, f"{col}{tr}", None, bold, fill=tot_fill, border=box)
put(d_, f"C{tr}", f"=IFERROR(SUMPRODUCT(B{DR0}:B{DR1},C{DR0}:C{DR1})/B{tr},0)", bold, PCT2, tot_fill, border=box)
d_[f"C{tr}"].comment = Comment("Balance-weighted average APR", "VailIT")

put(d_, "A17", "STRATEGY COMPARISON", sec_font)
header_row(d_, 18, 1, ["Strategy", "Monthly Debt\nPayment", "Months to\nDebt-Free", "Debt-Free\nDate",
                       "Total Interest", "Interest Saved\nvs Minimum", "Months Saved\nvs Minimum"], height=32)
NEV = lambda rng: f"IF(COUNTIF({rng},\"Never\")>0,\"Never\",MAX({rng}))"
rows = [
    ("Minimum payments only (no rollover)", f"=D{tr}", f"={NEV(f'G{DR0}:G{DR1}')}", f"=H{tr}"),
    ("Current plan (no rollover)", f"=E{tr}", f"={NEV(f'I{DR0}:I{DR1}')}", f"=J{tr}"),
    ("AVALANCHE - highest APR first + extra", "='Payoff Calc'!$B$11", "='Payoff Calc'!$B$12", "='Payoff Calc'!$D$12"),
    ("SNOWBALL - smallest balance first + extra", "='Payoff Calc'!$Z$11", "='Payoff Calc'!$Z$12", "='Payoff Calc'!$AB$12"),
]
for k, (lab, pay, mon, intr) in enumerate(rows):
    r = 19 + k
    put(d_, f"A{r}", lab, bold, border=box)
    put(d_, f"B{r}", pay, font, USD, border=box)
    put(d_, f"C{r}", mon, font, "0", border=box)
    put(d_, f"D{r}", f"=IF(ISNUMBER(C{r}),EDATE({START},C{r}),\"Never\")", font, MON, border=box)
    put(d_, f"E{r}", intr, font, USD, border=box)
    put(d_, f"F{r}", f"=IF(AND(ISNUMBER(E{r}),ISNUMBER($E$19)),$E$19-E{r},\"\")", bold, USD, border=box)
    put(d_, f"G{r}", f"=IF(AND(ISNUMBER(C{r}),ISNUMBER($C$19)),$C$19-C{r},\"\")", bold, "0", border=box)
d_.conditional_formatting.add("A21:G22", FormulaRule(
    formula=['OR(AND(ROW(A21)=21,$E$21<=$E$22),AND(ROW(A21)=22,$E$22<$E$21))'], fill=GRN_FILL))
put(d_, "A24", "Best strategy (lowest interest):", bold)
put(d_, "C24", '=IF(N(E21)<=N(E22),"Avalanche","Snowball")', Font(name=F, size=12, bold=True, color="548235"))
put(d_, "A25", '="Snowball costs $"&TEXT(ABS(N(E22)-N(E21)),"#,##0")&" more interest than Avalanche but clears your first debt in "'
                '&MIN(O8:O13)&" months (vs "&MIN(M8:M13)&" with Avalanche) - pick Snowball only if early wins keep you motivated."',
    font)
put(d_, "A26", "Notes: 'Never' means the payment does not cover monthly interest. Simulations run up to 360 months from the "
               "As-Of month. Rates are treated as fixed; promotional/variable APRs should be updated on the item tab.", sub_font)
for col, w in zip("ABCDEFGHIJKLMNOP", [40, 14, 11, 12, 12, 13, 11, 12, 12, 13, 11, 11, 13, 12, 13, 12]):
    d_.column_dimensions[col].width = w

# ================================================================= PAYOFF CALC
pc = ws_calc
put(pc, "A1", "Payoff simulation engine (do not edit) - month-by-month balances for Avalanche (left) and Snowball (right)", sec_font)
SIM0, SIM1 = 15, 374


def sim_block(c0, rank_col, label):
    col = lambda k: CL(c0 + k)
    put(pc, f"{col(0)}2", label, title_font)
    header_row(pc, 3, c0, ["Order", "Debt", "Start Bal", "APR", "Min Pmt", "Planned", "Payoff Month"])
    for k in range(6):
        r = 4 + k
        put(pc, f"{col(0)}{r}", k + 1, bold, border=box)
        mt = f"MATCH({col(0)}{r},'Debt Payoff'!${rank_col}$8:${rank_col}$13,0)"
        put(pc, f"{col(1)}{r}", f"=IFERROR(INDEX('Debt Payoff'!$A$8:$A$13,{mt}),\"\")", font, border=box)
        for j, src, f_ in ((2, "B", USD2), (3, "C", PCT2), (4, "D", USD2), (5, "E", USD2)):
            put(pc, f"{col(j)}{r}", f"=IFERROR(N(INDEX('Debt Payoff'!${src}$8:${src}$13,{mt})),0)", font, f_, border=box)
        endc = CL(c0 + 3 + 3 * k)
        put(pc, f"{col(6)}{r}", f"=IF({col(2)}{r}<=0,0,IF(COUNTIF({endc}{SIM0}:{endc}{SIM1},\">0\")>=360,\"Never\","
                                 f"COUNTIF({endc}{SIM0}:{endc}{SIM1},\">0\")+1))", bold, "0", border=box)
    put(pc, f"{col(0)}11", "Monthly pool", bold)
    put(pc, f"{col(1)}11", f"=SUM({col(5)}4:{col(5)}9)+'Debt Payoff'!$B$4", bold, USD2)
    put(pc, f"{col(0)}12", "Debt-free mo.", bold)
    put(pc, f"{col(1)}12", f"=IF(COUNTIF({col(6)}4:{col(6)}9,\"Never\")>0,\"Never\",MAX({col(6)}4:{col(6)}9))", bold, "0")
    put(pc, f"{col(2)}12", "Total interest", bold)
    put(pc, f"{col(3)}12", f"=SUM({CL(c0 + 20)}{SIM0}:{CL(c0 + 20)}{SIM1})", bold, USD2)
    hdr = ["Month"]
    for k in range(6):
        hdr += [f"D{k + 1} Owed", f"D{k + 1} Pay", f"D{k + 1} End"]
    hdr += ["Total Balance", "Interest", "Paid"]
    header_row(pc, 13, c0, hdr, height=20)
    owed = lambda k: CL(c0 + 1 + 3 * k)
    pay = lambda k: CL(c0 + 2 + 3 * k)
    end = lambda k: CL(c0 + 3 + 3 * k)
    tb, ti, tp = CL(c0 + 19), CL(c0 + 20), CL(c0 + 21)
    # month 0
    r = SIM0 - 1
    put(pc, f"{col(0)}{r}", 0)
    for k in range(6):
        put(pc, f"{end(k)}{r}", f"={col(2)}{4 + k}", font, USD2)
    put(pc, f"{tb}{r}", "=" + "+".join(f"{end(k)}{r}" for k in range(6)), font, USD2)
    pool = f"${col(1)}$11"
    for t in range(1, 361):
        r = SIM0 - 1 + t
        put(pc, f"{col(0)}{r}", t)
        for k in range(6):
            put(pc, f"{owed(k)}{r}", f"={end(k)}{r - 1}*(1+${col(3)}${4 + k}/12)", font, USD2)
        for k in range(6):
            before = "".join(f"-{pay(j)}{r}" for j in range(k))
            after = "".join(f"-MIN(${col(4)}${4 + j},{owed(j)}{r})" for j in range(k + 1, 6))
            put(pc, f"{pay(k)}{r}", f"=MAX(0,MIN({owed(k)}{r},{pool}{before}{after}))", font, USD2)
            put(pc, f"{end(k)}{r}", f"=IF({owed(k)}{r}-{pay(k)}{r}<0.005,0,{owed(k)}{r}-{pay(k)}{r})", font, USD2)
        put(pc, f"{tb}{r}", "=" + "+".join(f"{end(k)}{r}" for k in range(6)), font, USD2)
        put(pc, f"{ti}{r}", "=" + "+".join(f"({owed(k)}{r}-{end(k)}{r - 1})" for k in range(6)), font, USD2)
        put(pc, f"{tp}{r}", "=" + "+".join(f"{pay(k)}{r}" for k in range(6)), font, USD2)
    return tb


TB_A = sim_block(1, "K", "AVALANCHE")
TB_S = sim_block(25, "L", "SNOWBALL")
pc.freeze_panes = "B15"

# payoff chart on Debt Payoff
pl = LineChart()
pl.add_data(Reference(pc, min_col=20, min_row=SIM0 - 1, max_row=SIM0 + 59), titles_from_data=False)
pl.add_data(Reference(pc, min_col=44, min_row=SIM0 - 1, max_row=SIM0 + 59), titles_from_data=False)
pl.set_categories(Reference(pc, min_col=1, min_row=SIM0 - 1, max_row=SIM0 + 59))
from openpyxl.chart.series import SeriesLabel  # noqa: E402
pl.series[0].tx = SeriesLabel(v="Avalanche - total debt")
pl.series[1].tx = SeriesLabel(v="Snowball - total debt")
pl.series[0].graphicalProperties.line.solidFill = "C00000"
pl.series[1].graphicalProperties.line.solidFill = "2E75B6"
pl.series[1].graphicalProperties.line.dashStyle = "dash"
chart_common(pl, "Total Debt Balance - Avalanche vs Snowball (next 5 years)", "$", w=24, h=9)
pl.x_axis.title = "Months from now"
pl.x_axis.tickLblSkip = 6
pl.x_axis.tickMarkSkip = 6
unsmooth(pl)
d_.add_chart(pl, "A28")


# ================================================================= DASHBOARD
db = ws_dash
put(db, "A1", "VailIT Budget - Dashboard", title_font)
put(db, "A2", '="As of "&TEXT(AsOfDate,"mmmm d, yyyy")&"  |  All figures are formulas linked to Master and item tabs"', sub_font)
kpis = [
    ("Budget to Date", f"=Master!{BTD}{MTOT}", USD),
    ("Actual to Date", f"=Master!{ATD}{MTOT}", USD),
    ("Expense Variance", f"=Master!{VTD}{TYPE_ROW['Expense']}", USD),
    ("Total Debt Now", f"=Master!{CB}{TYPE_ROW['Debt']}", USD),
    ("Savings Balance", f"=Master!{CB}{TYPE_ROW['Savings']}", USD),
    ("Debt-Free (best plan)", "=IF(Recommendations!$H$3=\"\",\"\",Recommendations!$H$3)", MON),
]
for k, (lab, fml, f_) in enumerate(kpis):
    c = CL(1 + 2 * k)
    c2 = CL(2 + 2 * k)
    db.merge_cells(f"{c}4:{c2}4")
    db.merge_cells(f"{c}5:{c2}5")
    put(db, f"{c}4", lab, Font(name=F, size=9, bold=True, color="595959"), fill=sub_fill, align=center)
    put(db, f"{c}5", fml, Font(name=F, size=16, bold=True, color=NAVY), f_, sub_fill, center)
    db[f"{c2}4"].fill = sub_fill
    db[f"{c2}5"].fill = sub_fill
db.row_dimensions[5].height = 30
db.conditional_formatting.add("E5", FormulaRule(formula=["E5<0"], font=Font(color="C00000", bold=True)))

# ---- data tables (row 60+)
T0 = 68
put(db, f"A{T0 - 2}", "CHART DATA (calculated - feeds the charts above)", sec_font)
header_row(db, T0, 1, ["Month", "Total Budget", "Total Actual", "Cum. Budget", "Cum. Actual",
                       "Expense Budget", "Expense Actual", "Debt Payments", "Savings Deposits",
                       "Total Debt Balance", "Savings Balance", "Income"])
for mi, (cb, ca, cv) in enumerate(month_cols):
    r = T0 + 1 + mi
    put(db, f"A{r}", f"=Master!{CL(cb)}4", bold, MON, border=box)
    put(db, f"B{r}", f"=Master!{CL(cb)}{MTOT}", font, USD, border=box)
    put(db, f"C{r}", f"=IF(A{r}>AsOfDate,NA(),Master!{CL(ca)}{MTOT})", font, USD, border=box)
    put(db, f"D{r}", f"=SUM($B${T0 + 1}:B{r})", font, USD, border=box)
    put(db, f"E{r}", f"=IF(A{r}>AsOfDate,NA(),SUM($C${T0 + 1}:C{r}))", font, USD, border=box)
    put(db, f"F{r}", f"=Master!{CL(cb)}{TYPE_ROW['Expense']}", font, USD, border=box)
    put(db, f"G{r}", f"=IF(A{r}>AsOfDate,NA(),Master!{CL(ca)}{TYPE_ROW['Expense']})", font, USD, border=box)
    put(db, f"H{r}", f"=Master!{CL(ca)}{TYPE_ROW['Debt']}", font, USD, border=box)
    put(db, f"I{r}", f"=Master!{CL(ca)}{TYPE_ROW['Savings']}", font, USD, border=box)
    put(db, f"L{r}", "=Income", font, USD, border=box)
# balances by item (25 slots x 12)
B0 = T0 + 16
put(db, f"A{B0 - 1}", "Ending balance by item (debt & savings)", bold)
header_row(db, B0, 1, ["Item", "Type"] + [f"M{i + 1}" for i in range(12)], height=18)
for i in range(MR1 - MR0 + 1):
    r = B0 + 1 + i
    mr = MR0 + i
    put(db, f"A{r}", f"=IF(Master!$A{mr}=\"\",\"\",Master!$A{mr})", font, border=box)
    put(db, f"B{r}", f"=Master!$C{mr}", font, border=box)
    for mi in range(12):
        put(db, f"{CL(3 + mi)}{r}", f"=IF(OR($A{r}=\"\",$B{r}=\"Expense\",$B{r}=\"\"),0,"
                                     f"IFERROR(N(INDIRECT(\"'\"&$A{r}&\"'!J{ITEM_FIRST + mi}\")),0))", font, USD, border=box)
BL1 = B0 + 25
for mi in range(12):
    r = T0 + 1 + mi
    colm = CL(3 + mi)
    put(db, f"J{r}", f"=SUMIF($B${B0 + 1}:$B${BL1},\"Debt\",{colm}${B0 + 1}:{colm}${BL1})", font, USD, border=box)
    put(db, f"K{r}", f"=SUMIF($B${B0 + 1}:$B${BL1},\"Savings\",{colm}${B0 + 1}:{colm}${BL1})", font, USD, border=box)

# category x month actual
C0 = BL1 + 3
put(db, f"A{C0 - 1}", "Actual spending by category", bold)
header_row(db, C0, 1, ["Month"] + [f"=Setup!A{15 + i}" for i in range(len(CATEGORIES))], height=30)
for mi, (cb, ca, cv) in enumerate(month_cols):
    r = C0 + 1 + mi
    put(db, f"A{r}", f"=Master!{CL(cb)}4", bold, MON, border=box)
    for k in range(len(CATEGORIES)):
        put(db, f"{CL(2 + k)}{r}", f"=SUMIF(Master!$B${MR0}:$B${MR1},{CL(2 + k)}${C0},Master!{CL(ca)}${MR0}:{CL(ca)}${MR1})",
            font, USD, border=box)

# % of budget used, item x month (overlay)
P0 = C0 + 15
put(db, f"A{P0 - 1}", "Actual as % of budget, by item (overlay chart)", bold)
header_row(db, P0, 1, ["Month"] + [f"=Master!A{MR0 + i}" for i in range(len(ITEMS))], height=30)
for mi, (cb, ca, cv) in enumerate(month_cols):
    r = P0 + 1 + mi
    put(db, f"A{r}", f"=Master!{CL(cb)}4", bold, MON, border=box)
    for i in range(len(ITEMS)):
        mr = MR0 + i
        put(db, f"{CL(2 + i)}{r}", f"=IF($A{r}>AsOfDate,NA(),IF(N(Master!{CL(cb)}{mr})=0,NA(),Master!{CL(ca)}{mr}/Master!{CL(cb)}{mr}))",
            font, PCT, border=box)
    put(db, f"{CL(2 + len(ITEMS))}{r}", 1, GREY, PCT, border=box)
put(db, f"{CL(2 + len(ITEMS))}{P0}", "100% = on budget", hdr_font, fill=hdr_fill, align=center, border=box)
for c in range(1, 15):
    db.column_dimensions[CL(c)].width = 14

mcats = Reference(db, min_col=1, min_row=T0 + 1, max_row=T0 + 12)

c1 = BarChart()
c1.type = "col"
c1.add_data(Reference(db, min_col=2, min_row=T0, max_row=T0 + 12), titles_from_data=True)
c1.add_data(Reference(db, min_col=3, min_row=T0, max_row=T0 + 12), titles_from_data=True)
c1.set_categories(mcats)
chart_common(c1, "Total Budget vs Actual by Month", "$", w=16, h=8)
c1.x_axis.number_format = "mmm"
c1.series[0].graphicalProperties.solidFill = "A9C4EB"
c1.series[1].graphicalProperties.solidFill = NAVY
inc = LineChart()
inc.add_data(Reference(db, min_col=12, min_row=T0, max_row=T0 + 12), titles_from_data=True)
inc.series[0].graphicalProperties.line.solidFill = "548235"
inc.series[0].graphicalProperties.line.dashStyle = "dash"
c1 += inc
unsmooth(inc)
db.add_chart(c1, "A7")

c2 = LineChart()
c2.add_data(Reference(db, min_col=4, min_row=T0, max_row=T0 + 12), titles_from_data=True)
c2.add_data(Reference(db, min_col=5, min_row=T0, max_row=T0 + 12), titles_from_data=True)
c2.set_categories(mcats)
chart_common(c2, "Cumulative Budget vs Actual (overlay)", "$", w=16, h=8)
c2.x_axis.number_format = "mmm"
c2.series[0].graphicalProperties.line.dashStyle = "dash"
c2.series[0].graphicalProperties.line.solidFill = "A9C4EB"
c2.series[1].graphicalProperties.line.solidFill = NAVY
unsmooth(c2)
db.add_chart(c2, "H7")

c3 = BarChart()
c3.type = "col"
c3.grouping = "stacked"
c3.overlap = 100
c3.add_data(Reference(db, min_col=2, max_col=1 + len(CATEGORIES), min_row=C0, max_row=C0 + 12), titles_from_data=True)
c3.set_categories(Reference(db, min_col=1, min_row=C0 + 1, max_row=C0 + 12))
chart_common(c3, "Actual Spending by Category", "$", w=16, h=9)
c3.x_axis.number_format = "mmm"
db.add_chart(c3, "A24")

c4 = LineChart()
c4.add_data(Reference(db, min_col=10, max_col=11, min_row=T0, max_row=T0 + 12), titles_from_data=True)
c4.set_categories(mcats)
chart_common(c4, "Total Debt vs Savings Balance", "$", w=16, h=9)
c4.x_axis.number_format = "mmm"
c4.series[0].graphicalProperties.line.solidFill = "C00000"
c4.series[1].graphicalProperties.line.solidFill = "548235"
unsmooth(c4)
db.add_chart(c4, "H24")

c5 = LineChart()
c5.add_data(Reference(db, min_col=2, max_col=2 + len(ITEMS), min_row=P0, max_row=P0 + 12), titles_from_data=True)
c5.set_categories(Reference(db, min_col=1, min_row=P0 + 1, max_row=P0 + 12))
chart_common(c5, "Overlay: Each Item's Actual as % of Budget (100% = on budget)", "% of budget", w=31, h=10)
c5.x_axis.number_format = "mmm"
c5.y_axis.number_format = "0%"
c5.series[-1].graphicalProperties.line.solidFill = "000000"
c5.series[-1].graphicalProperties.line.dashStyle = "dash"
unsmooth(c5)
c5.y_axis.scaling.min = 0.4
c5.y_axis.scaling.max = 1.6
db.add_chart(c5, "A42")


# ================================================================= RECOMMENDATIONS
rc = ws_rec
put(rc, "A1", "Recommendations", title_font)
put(rc, "A2", "Generated live from your numbers - update entries and budgets and these update too.", sub_font)
rc.column_dimensions["A"].width = 6
rc.column_dimensions["B"].width = 150
for col in "CDEFG":
    rc.column_dimensions[col].width = 2
rc.column_dimensions["H"].width = 14
rc.column_dimensions["I"].width = 40
# helper cells (column H/I)
put(rc, "I2", "helper values (calc)", GREY)
helpers = {
    3: ("Best debt-free date", "=IF(ISNUMBER('Debt Payoff'!C21),IF('Debt Payoff'!C24=\"Avalanche\",'Debt Payoff'!D21,'Debt Payoff'!D22),\"\")", MON),
    4: ("Top-APR debt", "=IFERROR(INDEX('Debt Payoff'!$A$8:$A$13,MATCH(1,'Debt Payoff'!$K$8:$K$13,0)),\"\")", None),
    5: ("Top APR", "=IFERROR(INDEX('Debt Payoff'!$C$8:$C$13,MATCH(1,'Debt Payoff'!$K$8:$K$13,0)),0)", PCT2),
    6: ("Top-APR balance", "=IFERROR(INDEX('Debt Payoff'!$B$8:$B$13,MATCH(1,'Debt Payoff'!$K$8:$K$13,0)),0)", USD),
    7: ("Top-APR planned pmt", "=IFERROR(INDEX('Debt Payoff'!$E$8:$E$13,MATCH(1,'Debt Payoff'!$K$8:$K$13,0)),0)", USD),
    8: ("Monthly expense budget", f"=Master!{CMB}{TYPE_ROW['Expense']}", USD),
    9: ("Savings balance", f"=N(Master!{CB}{TYPE_ROW['Savings']})", USD),
    10: ("Monthly savings plan", f"=Master!{CMB}{TYPE_ROW['Savings']}", USD),
    11: ("Total monthly plan", f"=Master!{CMB}{MTOT}", USD),
    12: ("Avg underspend/mo (top item)", f"=IFERROR(MAX(0,INDEX(Master!${VTD}${MR0}:${VTD}${MR1},MATCH(LARGE(Master!${RK2}${MR0}:${RK2}${MR1},1),Master!${RK2}${MR0}:${RK2}${MR1},0)))/MAX(1,MonthsElapsed),0)", USD),
    13: ("Interest saved by redirect", "=IFERROR(IF(OR(H12<=0,H6<=0),0,(H7*NPER(H5/12,-H7,H6)-H6)-((H7+H12)*NPER(H5/12,-(H7+H12),H6)-H6)),0)", USD),
    14: ("Recent 3-mo avg expense", f"=IF(MonthsElapsed<5,0,AVERAGE(INDEX(Dashboard!$G${T0 + 1}:$G${T0 + 12},MonthsElapsed-3):INDEX(Dashboard!$G${T0 + 1}:$G${T0 + 12},MonthsElapsed-1)))", USD),
    15: ("First 3-mo avg expense", f"=AVERAGE(Dashboard!$G${T0 + 1}:$G${T0 + 3})", USD),
}
for r, (lab, fml, f_) in helpers.items():
    put(rc, f"I{r}", lab, GREY)
    put(rc, f"H{r}", fml, GREY, f_)

recs = []
recs.append(("DEBT STRATEGY",
             '=IF(COUNTA(\'Debt Payoff\'!A8:A13)=0,"No debts listed on Debt Payoff.",IF(NOT(ISNUMBER(\'Debt Payoff\'!C21)),'
             '"At the current payments your debts never pay off - raise payments above the monthly interest on Debt Payoff.",'
             '"Use the "&\'Debt Payoff\'!C24&" method: paying $"&TEXT(\'Debt Payoff\'!B21,"#,##0")&"/mo (your planned payments + $"'
             '&TEXT(\'Debt Payoff\'!B4,"#,##0")&" extra) makes you debt-free in "&IF(\'Debt Payoff\'!C24="Avalanche",\'Debt Payoff\'!C21,\'Debt Payoff\'!C22)'
             '&" months ("&TEXT(H3,"mmm yyyy")&") and saves $"&TEXT(IF(\'Debt Payoff\'!C24="Avalanche",\'Debt Payoff\'!F21,\'Debt Payoff\'!F22),"#,##0")'
             '&" in interest vs. paying minimums only."))'))
recs.append(("TARGET",
             '=IF(H4="","","Send every extra dollar to "&H4&" first ("&TEXT(H5,"0.00%")&" APR). Each $100 of principal paid there avoids about $"'
             '&TEXT(100*H5,"#,##0")&" of interest per year; once it is paid off, roll its $"&TEXT(H7,"#,##0")&"/mo payment into the next debt.")'))
recs.append(("HIGH-INTEREST",
             '=IF(H5>=0.15,H4&" charges "&TEXT(H5,"0.00%")&". Moving the $"&TEXT(H6,"#,##0")&" balance to a 0% balance-transfer card '
             '(typ. 3-5% fee) or a consolidation loan near 9% would cut interest by roughly $"&TEXT(H6*(H5-0.09),"#,##0")'
             '&"/yr. Stop new charges on this card while paying it down.","No debt above 15% APR - good. Keep any promotional rates on your radar.")'))
for k in (1, 2, 3):
    lg_ = f"LARGE(Master!${RK1}${MR0}:${RK1}${MR1},{k})"
    idx = f"MATCH({lg_},Master!${RK1}${MR0}:${RK1}${MR1},0)"
    recs.append((f"OVERSPEND #{k}",
                 f'=IF({lg_}<=0.5,IF({k}=1,"No expense items are over budget to date - nice work.",""),'
                 f'INDEX(Master!$A${MR0}:$A${MR1},{idx})&" is $"&TEXT({lg_},"#,##0")&" over budget to date ("'
                 f'&INDEX(Master!${MO}${MR0}:${MO}${MR1},{idx})&" of "&MonthsElapsed&" months over). Either trim it, or if the higher level is the new '
                 f'normal, record a realistic budget on the Change Log so the plan reflects reality.")'))
recs.append(("REALLOCATE",
             f'=IF(H12<5,"",INDEX(Master!$A${MR0}:$A${MR1},MATCH(LARGE(Master!${RK2}${MR0}:${RK2}${MR1},1),Master!${RK2}${MR0}:${RK2}${MR1},0))'
             f'&" runs about $"&TEXT(H12,"#,##0")&"/mo under budget. Redirecting that to "&H4&" would save about $"&TEXT(H13,"#,##0")'
             f'&" in interest and pay it off sooner. (Or lower that budget on the Change Log.)")'))
recs.append(("EMERGENCY FUND",
             '=IF(H8=0,"",IF(H9>=EFMonths*H8,"Emergency fund covers "&TEXT(H9/H8,"0.0")&" months of expenses (target "&EFMonths&"). '
             'Target met - consider sending extra cash to debt or investing.","Emergency fund covers "&TEXT(H9/H8,"0.0")&" months of expenses vs a "'
             '&EFMonths&"-month target (gap $"&TEXT(EFMonths*H8-H9,"#,##0")&"). At $"&TEXT(H10,"#,##0")&"/mo you reach it in about "'
             '&IF(H10>0,ROUNDUP((EFMonths*H8-H9)/H10,0)&" months.","- add a monthly contribution.")&" Keep at least 1 month funded before '
             'aggressive debt payoff, then split extra cash."))'))
recs.append(("CASH FLOW",
             '=IF(Income<=0,"Enter your monthly take-home income on Setup to see cash-flow guidance.",'
             '"Your current monthly plan is $"&TEXT(H11,"#,##0")&" = "&TEXT(H11/Income,"0%")&" of take-home income. "'
             '&IF(Income-H11>=0,"That leaves $"&TEXT(Income-H11,"#,##0")&"/mo unassigned - give every dollar a job: the extra-payment cell on Debt Payoff or savings.",'
             '"You are planning $"&TEXT(H11-Income,"#,##0")&"/mo MORE than you earn - cut expense budgets first."))'))
recs.append(("SAVINGS RATE",
             '=IF(Income<=0,"","Savings rate: "&TEXT(H10/Income,"0.0%")&" of take-home pay. "&IF(H10/Income<0.1,'
             '"Aim for 10-15% (incl. retirement) once high-interest debt is gone.","Solid - keep it up.")&" Debt payments are "'
             '&TEXT(Master!' + CMB + str(TYPE_ROW['Debt']) + '/Income,"0%")&" of take-home (under 20% is a healthy target).")'))
recs.append(("TREND",
             '=IF(H14=0,"Not enough history yet for a spending trend.","Average monthly expense spending over the last 3 full months was $"'
             '&TEXT(H14,"#,##0")&" vs $"&TEXT(H15,"#,##0")&" in the first 3 months ("&TEXT(H14/H15-1,"+0%;-0%")&"). "&IF(H14>H15*1.05,'
             '"Spending is creeping up - check the overlay chart on Dashboard for the item driving it.","Spending is stable or falling."))'))
recs.append(("HOUSEKEEPING",
             "Review this page monthly: log every payment on the item tabs, record budget changes (with a reason) on the Change Log, "
             "and re-run Debt Payoff with a new extra amount after raises, bonuses, or tax refunds - lump sums go to the Avalanche target."))
recs = [r_ for r_ in recs if r_[0] not in ("OVERSPEND #2", "OVERSPEND #3")] + [r_ for r_ in recs if r_[0] in ("OVERSPEND #2", "OVERSPEND #3")]
put(rc, "A3", "", hdr_font, fill=hdr_fill, align=center)
put(rc, "B3", "Recommendation", hdr_font, fill=hdr_fill)
for k, (lab, fml) in enumerate(recs):
    r = 4 + k * 2
    put(rc, f"A{r}", f'=IF(B{r + 1}="","","\u25CF")', Font(name=F, size=14, bold=True, color="548235"), align=center)
    put(rc, f"B{r}", f'=IF(B{r + 1}="","","{lab}")', Font(name=F, size=9, bold=True, color="548235"))
    put(rc, f"B{r + 1}", fml, Font(name=F, size=11), align=wrap)
    rc.merge_cells(f"A{r}:A{r + 1}")
    rc.row_dimensions[r + 1].height = 32

# ================================================================= HOW TO USE
h = ws_help
put(h, "A1", "VailIT Budget - How To Use", title_font)
h.column_dimensions["A"].width = 4
h.column_dimensions["B"].width = 120
lines = [
    ("TABS", None),
    ("Setup", "Budget year, start month, as-of date, income, alert threshold and category list."),
    ("Master", "Every budget item in one row with Budget / Actual / Variance for each month side by side, plus year-to-date totals."),
    ("Dashboard", "KPI tiles and charts: budget vs actual, cumulative overlay, category mix, debt vs savings, and a per-item overlay."),
    ("Recommendations", "Live, plain-English suggestions on debt strategy, overspending, reallocation, emergency fund and cash flow."),
    ("Debt Payoff", "Minimum vs current plan vs Avalanche vs Snowball, with an Extra Payment lever and payoff dates per debt."),
    ("Change Log", "Dated history of every budget change and why. Item tabs apply the new amount from its effective month on."),
    ("Item tabs", "One per budget item: settings, monthly detail (incl. interest and balance), two charts, and an entry log."),
    ("Item Template", "Blank item tab to copy when you add a new budget item."),
    ("Payoff Calc", "The month-by-month simulation behind Debt Payoff. Do not edit."),
    ("", None),
    ("CELL COLORS", None),
    ("Blue text on yellow", "Inputs - type here."),
    ("Black text", "Formulas - do not overwrite."),
    ("Green text", "Pulled from another tab."),
    ("", None),
    ("ADD A NEW BUDGET ITEM (about 30 seconds)", None),
    ("1.", "Right-click the 'Item Template' tab > Move or Copy > tick 'Create a copy' > OK. (Google Sheets: right-click > Duplicate.)"),
    ("2.", "Rename the copy to the item name, e.g. 'Home Insurance'. Avoid apostrophes (') in tab names."),
    ("3.", "On the new tab, set B4 to exactly the same name, then pick Category and Type and fill in the starting budget. "
           "For a loan or card also fill Starting Balance, APR and Minimum Payment."),
    ("4.", "On Master, type the same name into the next empty cell in column A. Everything else fills in automatically."),
    ("5.", "If it is a debt, also type the name into the next empty row on Debt Payoff (column A)."),
    ("Google Sheets", "The Apps Script in google-sheets/VailITBudget.gs adds a 'VailIT Budget' menu that does steps 1-5 for you."),
    ("", None),
    ("CHANGE A BUDGET", None),
    ("", "Don't overwrite the starting budget on the item tab. Add a row on Change Log: effective date, item, new monthly amount, reason. "
         "History stays intact and the 'Budget Change vs Prior Month' column and charts show the step."),
    ("", None),
    ("LOG SPENDING / PAYMENTS", None),
    ("", "Add a row to the item tab's ENTRY LOG (date, description, amount). For debts and savings, log each payment or deposit as a "
         "positive amount. Interest is calculated monthly from the APR/APY, so don't log it separately."),
    ("", None),
    ("ASSUMPTIONS", None),
    ("", "Interest accrues monthly at APR/12 on the prior month's ending balance (simple monthly compounding, as most cards and loans do). "
         "Future months use the planned (budgeted) payment for balance projections. Payoff simulations assume fixed rates and run up to 30 years. "
         "Consolidation estimate assumes ~9% APR; balance-transfer fees are typically 3-5%. All sample data is fictional - replace it."),
]
r = 3
for a, b in lines:
    if b is None:
        put(h, f"B{r}", a, sec_font)
    else:
        put(h, f"A{r}" if len(a) <= 3 else f"B{r}", a if len(a) <= 3 else None, bold)
        if len(a) > 3:
            put(h, f"B{r}", None)
            h[f"B{r}"].value = f"{a}:  {b}" if a else b
            h[f"B{r}"].font = font
        else:
            put(h, f"B{r}", b, font, align=wrap)
        h[f"B{r}"].alignment = wrap
    r += 1

# ---- print setup
def ps(ws, area, landscape=True):
    ws.print_area = area
    ws.page_setup.orientation = "landscape" if landscape else "portrait"
    ws.page_setup.fitToWidth = 1
    ws.page_setup.fitToHeight = 0
    ws.sheet_properties.pageSetUpPr.fitToPage = True


ps(ws_help, "A1:B40", False)
ps(ws_setup, "A1:D35")
ps(ws_master, f"A1:{last_data_col}{MTOT + 6}")
ps(ws_dash, "A1:N64")
ps(ws_rec, "A1:B28", False)
ps(ws_debt, "A1:P47")
ps(ws_log, "A1:G60")
for ws in item_sheets + [ws_tpl]:
    ps(ws, "A1:X60")
ps(ws_calc, "A1:V40")

wb.active = wb.sheetnames.index("Master")
for ws in wb.worksheets:
    ws.sheet_view.tabSelected = ws.title == "Master"
wb.save(OUT)
print("saved", OUT)
