# Gmail Mobile for Lumia — progress

**Status** — Standalone implementation complete in source. Windows ARM packaging and live device verification are pending.

See the [project structure](README.md#project-structure) for file locations and the [task list](TASK.md) for release checks.

## Implemented

| Area | Current behavior |
| --- | --- |
| Sign-in | The phone validates a Google app password over IMAP and stores it in Windows PasswordVault. Sign-out removes the saved credential. |
| Mailbox | The app lists up to 25 messages per folder. It fetches 32 KiB previews and requests up to 4 MiB when opening a partial message. |
| Reading | The MIME decoder prefers plain text and converts HTML to inert text. The detail page warns when a message is incomplete. |
| Sending | SMTP sends UTF-8 text with Base64 lines wrapped at 76 characters. |
| Trash | IMAP moves the selected message to Trash. The action is disabled inside Trash. |
| Drafts | Suspension saves a local draft for the current account. It remains separate from the Gmail Drafts folder. |
| Packaging | The UWP project uses managed mail services. The native DLL, desktop sign-in helper and OAuth credentials are excluded. |

## Verification

- Parsed the XAML, manifest and project XML. Checked source references, binding names and click handlers.
- Compiled the portable mail sources with C# 7.3 and temporary declarations for platform-specific boundaries. This check excludes the Windows socket implementation, credential vault and UI.
- Addressed the reported UWP errors in source. The SMTP encoder now wraps lines directly to avoid CS0103. Both socket copies use `System.Buffer.BlockCopy` to resolve CS0104.
- The existing parser tests cover legacy helpers only. No live account, network, signed ARM package or Lumia device was used for these checks.
