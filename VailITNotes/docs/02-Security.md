# 2. Security

## 2.1 How notes are encrypted

```
password ──PBKDF2-HMAC-SHA256, 600,000 rounds, random salt──▶ key-encryption key
                                                                   │ AES-256-GCM
random 256-bit data key ◀──────────── stored "wrapped" in the vault ┘
        │ AES-256-GCM, a fresh random nonce every time
        ▼
every note title, note body, history title and history body
```

* The **data key** is random and never changes. It is stored only in encrypted ("wrapped") form,
  locked with a key made from your password. Changing your password re-wraps the data key; the notes
  do not need to be re-encrypted.
* The password is **never stored**. Unlocking derives the key and tries to unwrap the data key;
  AES-GCM's authentication tag tells a wrong password apart from a right one.
* **600,000 PBKDF2 rounds** (the OWASP recommendation) make each password guess slow, about half a
  second. After 3 wrong tries the app also waits a little longer each time.
* Each encrypted value is **tied to its note** through GCM's associated data
  (`note:{id}:body` and so on). Swapping encrypted text between notes, or between a note and its
  history, is detected rather than silently accepted.
* Everything uses .NET's built-in `System.Security.Cryptography`, which calls Windows CNG.
  No third-party crypto.

Tags, the pinned and archived flags, tag colours and saved searches are encrypted with the same
key (`note:{id}:props` and `meta:{name}`). Advanced search decrypts notes in memory while it runs;
no search index or unencrypted copy is written to disk.

The vault is one SQLite file. Only these are stored **unencrypted**: note ids, created/modified
times, text lengths, and history version times. This lets the Open dialog sort and filter by date
without decrypting anything. SQLite's `secure_delete` is on, so deleted data is overwritten.

`settings.json` has no note text. It does hold the ids (random GUIDs) of the notes you had open.

Synced notes (see [Sync between PCs](05-Sync-Service.md)) are encrypted with a separate *sync key*,
protected by your *sync passphrase*, before they leave the PC. The sync service only ever sees
that encrypted form. Each PC's sync key and access token are kept inside its vault, protected by its
vault password. The details are in [5.7 Security](05-Sync-Service.md#57-security).

## 2.2 Locking

When the app locks (Ctrl+L, idle timeout, Windows lock, or minimizing if you turned that on), it:

1. saves every open note (encrypted),
2. closes the Open, History and Rename windows,
3. clears the text from every editor and its undo buffer, and hides the tab titles and window titles,
4. stops syncing and overwrites the data key and the sync key in memory with zeros,
5. asks .NET to free memory (`GC.Collect`).

## 2.3 What it does not protect against

Be realistic about these:

* **Malware or someone with control of your Windows account while the notes are unlocked.** They
  can read the screen, log the keyboard, or read the app's memory. No notes app can prevent that.
* **Copies of note text in memory.** .NET strings cannot be wiped, so pieces of note text can stay
  in memory (and in the page file or hibernation file) until Windows reuses that memory. Locking
  removes the app's references and drops the key, but cannot guarantee every copy is gone.
  BitLocker protects the page and hibernation files on disk.
* **The clipboard.** Text you copy stays on the Windows clipboard, and in clipboard history if
  Win+V history is turned on.
* **Exported .txt files** are not encrypted (the app warns you).
* **A weak password.** Someone with a copy of the vault file can try guesses offline. The slow
  key derivation helps, but a long passphrase helps far more.
* **A forgotten password.** There is no recovery, by design. The same goes for the sync passphrase.
* **A sync service you do not control.** It cannot read notes, but it could withhold or delete them,
  or send an older version. Run it yourself, and keep each PC's own vault backed up.
