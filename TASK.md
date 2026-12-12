# Gmail Mobile for Lumia — tasks

See [project structure](README.md#project-structure) and [verification status](PROGRESS.md).

## Standalone application

- [x] Remove the native DLL and OAuth configuration from the UWP build.
- [x] Add phone sign-in with a Google app password and Windows PasswordVault.
- [x] Connect to Gmail over TLS for IMAP and SMTP.
- [x] Implement folder discovery, bounded previews and message retrieval by UID.
- [x] Decode MIME text and display a warning for partial messages.
- [x] Send UTF-8 messages and move mail to Trash.
- [x] Save account-specific local drafts on suspension.
- [x] Replace the unsupported Base64 formatting overload and qualify both buffer copies.
- [x] Document phone setup, source layout and package assembly.

## Final Windows assembly

- [ ] Restore and build [GmailMobile.csproj](src/UwpApp/GmailMobile.csproj) in Release ARM using the [build instructions](README.md#building-the-package). Confirm CS0103 and CS0104 are resolved.
- [ ] Sign the ARM bundle and install it with its dependencies on a Lumia running Windows 10 Mobile build 15063 or later.

## Lumia verification

- [ ] Sign in on the phone, restart the app and confirm the saved account opens.
- [ ] Verify sign-out and recovery from a revoked app password.
- [ ] Switch folders during refresh and check that the selected folder stays visible.
- [ ] Open plain-text, HTML and partial messages. Check the size warning and Back navigation.
- [ ] Suspend and reopen a draft. Confirm another account cannot see it.
- [ ] Send a UTF-8 message to a test account and confirm delivery and the Sent copy.
- [ ] Move a test message to Trash and confirm it remains recoverable.
