/**
 * VailIT Budget - Google Sheets helper menu
 *
 * Install: in the Google Sheet made from VailITBudget.xlsx, open
 * Extensions > Apps Script, replace Code.gs with this file, Save, then reload
 * the spreadsheet. A "VailIT Budget" menu appears. The first run asks you to
 * authorize the script (it only touches this spreadsheet).
 *
 * Layout constants below match the workbook built by tools/build_workbook.py.
 */

var CFG = {
  template: 'Item Template',
  master: 'Master', masterFirst: 6, masterLast: 30,
  debt: 'Debt Payoff', debtFirst: 8, debtLast: 13,
  log: 'Change Log', logFirst: 5, logLast: 504,
  entryFirst: 33, entryLast: 532,
  types: ['Expense', 'Debt', 'Savings']
};

function onOpen() {
  SpreadsheetApp.getUi()
    .createMenu('VailIT Budget')
    .addItem('Add new budget item...', 'showAddItem')
    .addItem('Log a transaction / payment...', 'showLogEntry')
    .addItem('Change a budget amount...', 'showLogChange')
    .addSeparator()
    .addItem('Go to Dashboard', 'goDashboard')
    .addItem('Go to Recommendations', 'goRecommendations')
    .addToUi();
}

function goDashboard() { activate_('Dashboard'); }
function goRecommendations() { activate_('Recommendations'); }
function activate_(name) {
  var sh = SpreadsheetApp.getActive().getSheetByName(name);
  if (sh) sh.activate();
}

/* ------------------------------------------------------------ helpers */

function itemNames_() {
  var sh = SpreadsheetApp.getActive().getSheetByName(CFG.master);
  return sh.getRange(CFG.masterFirst, 1, CFG.masterLast - CFG.masterFirst + 1, 1)
    .getValues().map(function (r) { return String(r[0]).trim(); })
    .filter(function (v) { return v; });
}

function categories_() {
  var sh = SpreadsheetApp.getActive().getSheetByName('Setup');
  return sh.getRange('A15:A34').getValues().map(function (r) { return String(r[0]).trim(); })
    .filter(function (v) { return v; });
}

function firstEmptyRow_(sheet, col, first, last) {
  var vals = sheet.getRange(first, col, last - first + 1, 1).getValues();
  for (var i = 0; i < vals.length; i++) {
    if (vals[i][0] === '' || vals[i][0] === null) return first + i;
  }
  return -1;
}

function options_(list) {
  return list.map(function (v) {
    var e = String(v).replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/"/g, '&quot;');
    return '<option value="' + e + '">' + e + '</option>';
  }).join('');
}

function dialog_(title, body, height) {
  var html = HtmlService.createHtmlOutput(
    '<style>body{font-family:Arial,sans-serif;font-size:13px;margin:12px}label{display:block;margin-top:8px;font-weight:bold}' +
    'input,select{width:100%;padding:5px;box-sizing:border-box}button{margin-top:14px;padding:7px 16px;background:#1F3864;color:#fff;border:0;border-radius:3px;cursor:pointer}' +
    '.hint{color:#666;font-size:11px;font-weight:normal}#msg{color:#C00000;margin-top:8px}</style>' + body)
    .setWidth(380).setHeight(height || 460);
  SpreadsheetApp.getUi().showModalDialog(html, title);
}

/* ------------------------------------------------------------ add item */

function showAddItem() {
  dialog_('Add new budget item',
    '<label>Item name <span class="hint">(becomes the tab name; no apostrophes)</span></label><input id="name">' +
    '<label>Category</label><select id="cat">' + options_(categories_()) + '</select>' +
    '<label>Type</label><select id="type">' + options_(CFG.types) + '</select>' +
    '<label>Monthly budget ($)</label><input id="budget" type="number" step="0.01">' +
    '<label>Starting balance ($) <span class="hint">debt / savings only</span></label><input id="bal" type="number" step="0.01">' +
    '<label>Interest rate % <span class="hint">APR for debt, APY for savings</span></label><input id="rate" type="number" step="0.01">' +
    '<label>Minimum payment ($) <span class="hint">debt only</span></label><input id="minp" type="number" step="0.01">' +
    '<button onclick="go()">Create item</button><div id="msg"></div>' +
    '<script>function v(i){return document.getElementById(i).value}' +
    'function go(){document.getElementById("msg").textContent="Working...";google.script.run' +
    '.withSuccessHandler(function(){google.script.host.close()})' +
    '.withFailureHandler(function(e){document.getElementById("msg").textContent=e.message})' +
    '.addItem({name:v("name"),cat:v("cat"),type:v("type"),budget:v("budget"),bal:v("bal"),rate:v("rate"),minp:v("minp")})}</script>',
    520);
}

function addItem(f) {
  var ss = SpreadsheetApp.getActive();
  var name = String(f.name || '').trim();
  if (!name) throw new Error('Enter an item name.');
  if (/['\[\]\*\?\/\\:]/.test(name)) throw new Error("Name can't contain ' [ ] * ? / \\ :");
  if (ss.getSheetByName(name)) throw new Error('A tab named "' + name + '" already exists.');
  var tpl = ss.getSheetByName(CFG.template);
  if (!tpl) throw new Error('Template tab "' + CFG.template + '" not found.');

  var master = ss.getSheetByName(CFG.master);
  var mRow = firstEmptyRow_(master, 1, CFG.masterFirst, CFG.masterLast);
  if (mRow < 0) throw new Error('Master is full (25 items). Insert rows inside the Master table first.');

  var sh = tpl.copyTo(ss).setName(name);
  ss.setActiveSheet(sh);
  ss.moveActiveSheet(ss.getSheetByName(CFG.template).getIndex()); // just before the template
  sh.getRange('A2').setValue('Blue/yellow cells are inputs. Log every transaction in the ENTRY LOG (row 33+). ' +
    'Change the budget over time on the Change Log tab.').setFontColor('#595959').setFontWeight('normal');
  var num = function (x) { return x === '' || x === undefined ? '' : Number(x); };
  sh.getRange('B4:B10').setValues([[name], [f.cat], [f.type], [num(f.budget)], [num(f.bal)],
    [f.rate === '' ? '' : Number(f.rate) / 100], [num(f.minp)]]);

  master.getRange(mRow, 1).setValue(name);
  if (f.type === 'Debt') {
    var debt = ss.getSheetByName(CFG.debt);
    var dRow = firstEmptyRow_(debt, 1, CFG.debtFirst, CFG.debtLast);
    if (dRow > 0) debt.getRange(dRow, 1).setValue(name);
    else SpreadsheetApp.getUi().alert('Debt Payoff has 6 debt slots and all are used - add this one manually.');
  }
  SpreadsheetApp.flush();
}

/* ------------------------------------------------------------ log entry */

function showLogEntry() {
  var today = Utilities.formatDate(new Date(), Session.getScriptTimeZone(), 'yyyy-MM-dd');
  dialog_('Log a transaction / payment',
    '<label>Item</label><select id="item">' + options_(itemNames_()) + '</select>' +
    '<label>Date</label><input id="d" type="date" value="' + today + '">' +
    '<label>Description</label><input id="desc">' +
    '<label>Amount ($) <span class="hint">payments & deposits are positive</span></label><input id="amt" type="number" step="0.01">' +
    '<label>Paid with / account</label><input id="acct">' +
    '<label>Notes</label><input id="notes">' +
    '<button onclick="go(false)">Save</button> <button onclick="go(true)">Save &amp; add another</button><div id="msg"></div>' +
    '<script>function v(i){return document.getElementById(i).value}' +
    'function go(again){document.getElementById("msg").textContent="Saving...";google.script.run' +
    '.withSuccessHandler(function(){if(again){["desc","amt","notes"].forEach(function(i){document.getElementById(i).value=""});' +
    'document.getElementById("msg").textContent="Saved."}else google.script.host.close()})' +
    '.withFailureHandler(function(e){document.getElementById("msg").textContent=e.message})' +
    '.logEntry({item:v("item"),d:v("d"),desc:v("desc"),amt:v("amt"),acct:v("acct"),notes:v("notes")})}</script>',
    480);
}

function logEntry(f) {
  var sh = SpreadsheetApp.getActive().getSheetByName(f.item);
  if (!sh) throw new Error('No tab named "' + f.item + '".');
  if (!f.d || f.amt === '') throw new Error('Date and amount are required.');
  var row = firstEmptyRow_(sh, 1, CFG.entryFirst, CFG.entryLast);
  if (row < 0) throw new Error('Entry log is full - insert rows inside the log (above row ' + CFG.entryLast + ').');
  var p = f.d.split('-');
  sh.getRange(row, 1, 1, 5).setValues([[new Date(+p[0], +p[1] - 1, +p[2]), f.desc, Number(f.amt), f.acct, f.notes]]);
}

/* ------------------------------------------------------------ budget change */

function showLogChange() {
  var today = Utilities.formatDate(new Date(), Session.getScriptTimeZone(), 'yyyy-MM-dd');
  dialog_('Change a budget amount',
    '<label>Item</label><select id="item">' + options_(itemNames_()) + '</select>' +
    '<label>Effective date <span class="hint">applies from this month on</span></label><input id="d" type="date" value="' + today + '">' +
    '<label>New monthly budget ($)</label><input id="amt" type="number" step="0.01">' +
    '<label>Reason</label><input id="why">' +
    '<button onclick="go()">Record change</button><div id="msg"></div>' +
    '<script>function v(i){return document.getElementById(i).value}' +
    'function go(){document.getElementById("msg").textContent="Saving...";google.script.run' +
    '.withSuccessHandler(function(){google.script.host.close()})' +
    '.withFailureHandler(function(e){document.getElementById("msg").textContent=e.message})' +
    '.logChange({item:v("item"),d:v("d"),amt:v("amt"),why:v("why")})}</script>',
    380);
}

function logChange(f) {
  var sh = SpreadsheetApp.getActive().getSheetByName(CFG.log);
  if (!f.d || f.amt === '') throw new Error('Date and amount are required.');
  var row = firstEmptyRow_(sh, 1, CFG.logFirst, CFG.logLast);
  if (row < 0) throw new Error('Change Log is full.');
  var p = f.d.split('-');
  sh.getRange(row, 1, 1, 2).setValues([[new Date(+p[0], +p[1] - 1, +p[2]), f.item]]);
  sh.getRange(row, 4).setValue(Number(f.amt));
  sh.getRange(row, 7).setValue(f.why);
}
