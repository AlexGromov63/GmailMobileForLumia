# Gmail Mobile for Lumia — tasks

## Reader and mail reliability

- [x] Stream the original message to temporary storage in 64 KiB chunks (up to 64 MiB) and show decoded text as it arrives.
- [x] Decode MIME incrementally with state that survives network chunk boundaries.
- [x] Select one plain/HTML representation, flatten forwarded messages, and skip unsupported parts without losing the rest of the message.
- [x] Decode attachments to temporary files and open or save them from the reader.
- [x] Mark opened messages as read on Gmail without blocking reading.
- [x] Add reader cancel, retry and page controls with localized labels.
- [x] Cancel loads when leaving a page, cancel obsolete mailbox refreshes, and queue a reload after navigation.
- [x] Delete reader files on close and clean stale temporary folders at launch.
- [x] Serialize draft writes and reset network timeouts on each I/O operation.
- [x] Verify MIME and reader behavior with portable tests over many chunk boundaries.

## Standalone application

- [x] Remove the native DLL and OAuth configuration from the UWP build.
- [x] Add phone sign-in with a Google app password and Windows PasswordVault.
- [x] Connect to Gmail over TLS for IMAP and SMTP.
- [x] Implement folder discovery, category search and UID-based retrieval.
- [x] Send UTF-8 messages and move mail to Trash.
- [x] Add the Windows 10 Mobile theme system, split inbox and English/Russian settings.
- [x] Prepare low-memory builds: .NET Native, small list previews, disk-backed reading and no background polling.
- [x] Document phone setup, source layout and package assembly.

## Lumia verification

- [ ] Build Release ARM and install the signed package with dependencies.
- [ ] Sign in on the phone, restart the app and confirm the saved account opens.
- [ ] Verify sign-out and recovery from a revoked app password.
- [ ] Switch folders and categories during refresh; confirm selections survive returning to the mailbox.
- [ ] Open a large plain message, a large HTML message and one with attachments. Confirm text appears before the download finishes, pages navigate, attachments open, and Save original works.
- [ ] Cancel a large load, tap Retry, and press Back during loading; confirm cancellation, retry and cleanup behave consistently.
- [ ] Confirm opened messages are marked read in Gmail and the mailbox list updates without a full refresh.
- [ ] Switch to Russian in Settings and confirm all pages, reader controls and dialogs change without a restart.
- [ ] Check memory and temporary storage in Release ARM with Diagnostic Tools; confirm reader files disappear after leaving the reader.
- [ ] Leave the mailbox open for 10 minutes and confirm no background data use or battery drain.
- [ ] Suspend and reopen a draft. Confirm another account cannot see it, and that pressing Back keeps the draft.
- [ ] Send a UTF-8 message to a test account and confirm delivery and the Sent copy.
- [ ] Move a test message to Trash and confirm it remains recoverable.

## Release source review

- [x] Preserve existing workspace fixes and review the shipping managed sources.
- [x] Handle an empty credential locker during sign-out and credential rejection.
- [x] Keep UTF-16 message page ranges fixed when a surrogate pair crosses a boundary.
- [x] Exclude the MIME boundary CRLF from decoded attachment payloads.
- [x] Allow later readable MIME alternatives after an unsupported transfer encoding.
- [x] Complete startup cleanup once before opening any reader.
- [x] Refresh authentication state after returning from a rejected account operation.
- [x] Block sending until draft restoration finishes.
- [x] Include .NET Native application metadata directives for runtime XAML bindings.
- [x] Align the default Windows SDK with the documented phone toolchain.
- [x] Add a signed ARM packaging script that rejects placeholder publisher details.
- [ ] Set the actual publisher identity and select the release signing certificate.
- [ ] Execute the Windows release packaging script and resolve any toolchain errors.
- [ ] Complete the Lumia verification checklist before release distribution.

## Final functionality pass

- [x] Compile the shipping services, models, localization and view models with C# 7.3 using local Windows substitutes.
- [x] Execute framework-free checks for MIME, attachment byte integrity, Unicode paging and reader file lifetimes.
- [x] Exercise scripted IMAP/SMTP, credential recovery, composer state and navigation cancellation.
- [x] Fix empty, whitespace-only and malformed alternatives hiding later readable content.
- [x] Support IMAP literal folder names.
- [x] Ensure disabled commands cannot execute.
- [x] Refresh cached localized message properties without network access.
- [x] Verify reader retry, page commands, cancellation and close.
- [x] Complete all 15 final check groups with no failures and validate whitespace.

## Certificate and build changes

- [x] Review uncommitted publisher identity, signing automation and build instructions.
- [x] Preserve the chosen sideload publisher and first-time automatic certificate creation.
- [x] Match the full certificate Subject and filter invalid/private-key/signing-usage failures before selection.
- [x] Generate an RSA/SHA256 code-signing certificate with non-CA constraints and export only the public CER.
- [x] Keep existing unusable keys intact and provide an explicit thumbprint override.
- [x] Document certificate selection, Release ARM packaging and installation for VS 2017.
- [x] Verify signing/build configuration consistency and whitespace without changing app behavior.

## Windows Mobile dependency compatibility

- [x] Diagnose NU1202 and the consequent unresolved CodePagesEncodingProvider.
- [x] Pin CodePages to the .NET Standard 1.3-compatible 4.3.0 package without raising the phone minimum.
- [x] Document clearing stale build outputs and restoring packages on Windows.
- [x] Verify NuGet accepts the candidate netstandard1.3 framework for UAP 15063 and rejects netstandard2.0.

## Windows build warnings

- [x] Trace NU1605 to the CodePages override changing the legacy runtime dependency graph.
- [x] Use CodePages 4.0.1 supplied by the UWP metapackage instead of a separate override.
- [x] Change Default.rd.xml to Content for discovery by .NET Native.
- [x] Add a source-check assertion for the runtime-directive Content item.
- [x] Confirm the repository has no explicit Microsoft.UI.Xaml.Markup/WinUI dependency.
- [x] Update documentation with clean restore, SDK repair and diagnostic logging steps.
- [x] Verify NuGet dependency-group selection, project configuration and all 15 functionality/source check groups.
- [ ] Confirm a full NuGet restore and SDK reference resolution on Windows; the download attempt here could not complete.

## Native Release x86 crash

- [x] Review startup changes and record the reported configuration/unknown SDK.
- [x] Add startup diagnostics and preserve the original navigation exception.
- [x] Generate Release PDBs while keeping .NET Native and optimization enabled.
- [x] Document exact VS 2017 crash/SDK/call-stack collection steps.
- [x] Obtain Debug x86 comparison and SDK versions: starts successfully, minimum 15063 / target 16299.
- [ ] Obtain Windows OS build, Release crash timing and native call stack.
- [ ] Diagnose and fix the native crash from those observations.

## Sign-in label clipping

- [x] Remove the negative hyperlink margin that placed text outside the dialog viewport.
- [x] Wrap the localized password link/title and keep the link inside a nonnegative padded touch target.
- [x] Check sign-in XAML structure and layout settings.

## Native loader / emulation investigation

- [x] Inspect the SyChpe32 module-load log and distinguish it from a call stack.
- [x] Correct interpretation of the .NET Native launcher EXE's missing-symbol notice.
- [x] Add DesktopDiagnostic x86 with managed runtime and Release optimization/constants.
- [x] Keep all Release native configurations and Release ARM packaging intact.
- [x] Match the repository SDK target to the confirmed installed 16299 SDK while retaining minimum 15063.
- [x] Document the comparison and exact native stack/DLL-load evidence needed.
- [x] Confirm host: VMware Fusion on Apple M4; user reports an empty call stack.
- [x] Confirm DesktopDiagnostic x86 works in VMware Fusion on Apple M4.
- [ ] Obtain the host Windows version and native crash frames if resuming the separate native Release x86 investigation.

## HTML email rendering and link display

**Status:** implemented; all 15 portable/source check groups pass. Phone acceptance still requires opening real HTML, multipart and long messages on the Lumia/Release ARM build.

- [x] Choose one body representation for each message (plain text when a plain alternative exists, otherwise HTML) and never show both.
- [x] Convert HTML into inert styled line records: headings, bold/italic/underline/monospace, lists, quotes, rules, tables, preformatted text and image placeholders.
- [x] Keep every record self-contained so a 16,000-character page decodes without the previous page.
- [x] Turn HTML anchors and plain-text URLs, addresses and `<angle-bracketed>` links into clickable, styled links; keep ordinary bracket text.
- [x] Open only `http(s)` and `mailto` targets; drop scripts, event handlers and remote image loading.
- [x] Preserve progressive first page, paging, cancel/retry, attachments, Save original and 64 MiB streaming limits.
- [x] Show the formatted body in the reader with a subject/sender header card and a separated body area.
- [x] Add portable checks for chunk invariance, 1/7/64/1000/4096/9000/16000-char page splits, framing-character escaping, link sanitizing, malformed markup, surrogate-pair boundaries, over-long URLs, HTML-first alternatives and end-to-end reader rendering.
- [ ] Open a real HTML-only message, a multipart/alternative message, a long HTML message and a plain-text message with bracketed URLs on the phone in Release ARM; confirm formatting, link opening and paging.

## Folder icons and language row layout

- [x] Stop pinning `SymbolIcon` to a fixed 16/20/22 px box: it has no font size and never scales its glyph, so the folder picker (Inbox, Sent, Drafts, Trash), the Gmail category strip and the appearance row clipped their icons.
- [x] Align the English/Russian rows: one shared left edge for the radio glyph, label and divider; vertically centred labels; full-width divider inside the card; accessible names from the active language.
- [x] Add a source check that rejects fixed-size `SymbolIcon` elements so the clipping cannot regress.
