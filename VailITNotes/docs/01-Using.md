# 1. Using VailITNotes

## 1.1 First start and unlocking

The first time it runs, VailITNotes asks you to choose a password (at least 8 characters). After
that it asks for the password every time it starts.

Only one copy runs at a time. Starting it again (for example from the Start menu) just brings the
running copy to the front.

## 1.2 Notes

| To | Do this |
|---|---|
| Create a note | **Ctrl+N** (or the **+** at the end of the tab bar, or double-click an empty part of the tab bar). Type a title and press Enter. Leave the title blank to get "Note 2026-12-05 14:30". |
| Create a note from anywhere in Windows | **Ctrl+Alt+N**. This brings VailITNotes forward with a new note. You can turn it off in Settings. |
| Rename | **F2**, or double-click the tab |
| Insert the date and time | **F5** |
| Delete | *File > Delete Note*, or select it in the Open dialog and press Delete |
| Export a copy as a .txt file | *File > Export as Text* (the file is **not** encrypted) |

**Time stamps.** Every note records when it was created and last modified. Both appear in the
status bar and in the Open dialog. New notes also start with the date and time on the first line;
you can turn this off and change the format in Settings.

**Saving.** Notes are saved (encrypted) about a second after you stop typing, and at least every
10 seconds while you type. The tab shows ● while there are unsaved changes, and the status bar shows
*Editing* or *Saved*.

## 1.3 Finding and opening notes (Ctrl+O)

The Open dialog lists every note, newest first.

* **Search box**: matches note titles as you type. Tick **Search note text too** to also search
  inside notes. When you open a note found this way, the first match is selected.
* **Date**: choose *Modified* or *Created*, then tick **from** and/or **to**. You can also click
  *Today*, *7 days* or *Any date*.
* Click a column heading to sort by it. Press Up and Down in the search box to move through the list.
* **Open** (or Enter, or double-click) opens the note as a tab in the current window.
  **Open in New Window** opens it in a new window. You can select several notes at once.

If a note is already open, VailITNotes switches to it instead of opening it twice.

## 1.4 Find and replace

| | |
|---|---|
| **Ctrl+F** | Find |
| **Ctrl+H** | Replace |
| **F3 / Shift+F3** | Find next / previous (works after the Find box is closed too) |
| **Ctrl+G** | Go to line |

Options: *Match case*, *Whole word*, *Regular expression* (.NET syntax; use `$1` in the
replacement for groups) and *Wrap around*. **Replace All** is one step, so Ctrl+Z undoes all of it.

## 1.5 History (Ctrl+Shift+H)

VailITNotes keeps earlier versions of each note:

* when you open a note (if it changed since its last version),
* every 10 minutes while you edit (you can change this in Settings),
* when you press **Ctrl+S**,
* when you close the note's tab or window.

A version is only saved when the text has changed. The History window lists the versions, newest
first, with a preview. **Restore This Version** first saves the current text as a version, so a
restore can itself be undone. Settings controls how many versions each note keeps (100 by default;
0 keeps all of them).

## 1.6 Tabs and windows

* **Ctrl+Tab / Ctrl+Shift+Tab** (or Ctrl+PageDown / Ctrl+PageUp) move between tabs.
* **Ctrl+W** or the **×** on a tab (or a middle-click on the tab) closes it.
* **Drag a tab** sideways to reorder it.
* **Drag a tab down, off the tab bar**, and let go:
  * over another VailITNotes window, the note moves into that window;
  * anywhere else, it opens in a new window at that spot.
* Right-click a tab for Rename, History, **Move to New Window**, Close and Close Others.
* **Ctrl+Shift+N** opens a new empty window.
* Closing the last window exits the app. *File > Exit* closes every window. If you leave
  *Reopen my notes and windows* on in Settings, your windows and tabs come back next time.

## 1.7 Locking

* **Ctrl+L** locks right away.
* The app **locks itself** after 5 minutes without keyboard or mouse use in its windows (you can
  change this in Settings; 0 = never).
* It also locks when you **lock Windows** (Win+L) or switch user. You can turn this off.
  It can also lock when a window is **minimized** (off by default).

When locked, every window shows a password box instead of your notes. The note text is cleared
from the editors and the encryption key is wiped from memory. Unlocking in any window unlocks them
all, and you return to the same place in each note. (Undo history from before the lock is not
kept.)

## 1.8 View and settings

*View* menu: **Line Numbers**, **Column Position** (Ln/Col in the status bar), **Status Bar**,
**Word Wrap** (Alt+Z), **Theme** (Match Windows / Light / Dark), and bigger or smaller text
(Ctrl++ / Ctrl+-).

*Tools > Settings* (Ctrl+,) has all of these, plus: editor font, tab width, the time stamp format,
auto-lock options, history options, the Ctrl+Alt+N hotkey, whether to reopen your notes at start,
and the sync options (see 1.10).

> On some keyboard layouts **Ctrl+Alt is AltGr**. If AltGr+N types a letter you need, turn off the
> hotkey in Settings.

## 1.9 Password and backups

* *File > Change Password* re-protects your notes with a new password. This is quick: the notes
  themselves are not re-encrypted.
* *File > Back Up Vault* saves a copy of the encrypted vault (it opens with the password you have
  at the time of the backup). To restore one, exit VailITNotes and copy the backup over
  `%APPDATA%\VailITNotes\notes.vault`.

## 1.10 Sync between PCs

If you use VailITNotes on more than one PC, the optional **VailITNotes Sync Service** can keep
notes the same on all of them. It is end-to-end encrypted: the service cannot read your notes.
Setting it up is described in [Sync between PCs](05-Sync-Service.md). Once connected:

* *File > Sync This Note* (or right-click a tab) turns sync on or off for a note. The status bar
  shows *Synced* or *Local only*, and the Open dialog has a *Sync* column.
* *Tools > Sync…* connects this PC, lists the notes on the service (add one here, remove one, or
  restore a deleted one) and the PCs using it. *Tools > Sync Now* (Ctrl+Shift+Y) syncs at once.
* When a note changes on another PC, an open copy updates in place and the status bar says so.
* If the same lines were changed on two PCs, a yellow bar appears on the note: click *Review…*
  (or *Tools > Review Sync Conflicts*) to compare both versions side by side and save the result.
* Deleting a synced note deletes it on your other PCs too (it can be restored from *Tools > Sync*
  for 90 days).
* *Tools > Settings > Sync* chooses whether new notes are synced, and whether notes made on other
  PCs are added here automatically.
