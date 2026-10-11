# Backup and restore drill (R27, RC-3)

Run this once on a copy of the production server before the first production migration, and again every quarter. The point is to know, with a stopwatch, that a backup can be restored and that the application works on the restored database.

## What is backed up

| Item | Why it matters | How |
|---|---|---|
| The SQL Server database (`BMP_DB`) | All business data, the audit log, the stock and cash ledgers | Full backup nightly, differential every 4 hours, log backup every 15 minutes (recovery model FULL) |
| The Data Protection key ring (table `DataProtectionKeys`, inside the database) | Without it the encrypted gateway secrets cannot be read | Comes with the database. The certificate that protects the key ring (`DataProtection:CertificateThumbprint`) is **not** in the database: export it with its private key and keep it in the password vault |
| The JWT signing certificate (`Jwt:CertificateThumbprint`) | A new one only forces everyone to sign in again, so this is a convenience, not a loss | Export and keep with the other certificate |
| Uploaded files (the attachment folder) | Documents attached to records | File copy of the attachment folder after each database full backup |
| The release folder and `deploy/*.sql` | To rebuild the site | They are in git; tag each release |

## The drill

1. **Take a full backup** on production (or a copy of it) and write down the time it took and the file size.
   ```sql
   BACKUP DATABASE [BMP_DB] TO DISK = N'D:\Backups\BMP_DB_drill.bak' WITH COMPRESSION, CHECKSUM, STATS = 10;
   RESTORE VERIFYONLY FROM DISK = N'D:\Backups\BMP_DB_drill.bak' WITH CHECKSUM;
   ```
2. **Restore it under another name** on a different server or instance.
   ```sql
   RESTORE DATABASE [BMP_DB_drill] FROM DISK = N'D:\Backups\BMP_DB_drill.bak'
     WITH MOVE 'BMP_DB' TO N'D:\Data\BMP_DB_drill.mdf', MOVE 'BMP_DB_log' TO N'D:\Data\BMP_DB_drill_log.ldf', STATS = 10;
   ```
   Note the restore time.
3. **Re-create the application login's rights** on the restored copy: run `deploy/stock-ledger-permissions.sql`, `deploy/ledger-permissions-finance.sql` and `deploy/audit-log-permissions.sql` with `AppUser` set to the application's database user (a restored database brings the permissions with it, but the login on a new server needs mapping to the user: `ALTER USER [app] WITH LOGIN = [app];`).
4. **Point a test copy of the Web host at it** (connection string through user secrets or an environment variable, never a settings file) and check:
   - the migrations report nothing pending (`dotnet ef migrations list` shows all applied);
   - sign in with a known account; open an invoice, a payment and the stock on hand;
   - the stock reconciliation page says everything agrees with the ledger;
   - an online payment gateway page opens (the key ring decrypts only with the certificate from the vault: if it shows an error, the certificate step was missed);
   - an attachment opens (the file copy was restored).
5. **Point-in-time check**: restore the full backup with `NORECOVERY`, apply the log backups with `STOPAT` a few minutes before a known invoice was issued, and confirm the invoice is absent and the numbering has no gap before it.
6. **Write the result** below and in RC-3 of `docs/Release Checklist.md`: date, who, backup time, restore time, size, what failed.

## Targets

| Target | Value |
|---|---|
| Recovery point objective (data you can lose) | 15 minutes |
| Recovery time objective (time to be working again) | 2 hours |

If the drill misses a target, fix the cause (disk, network, log chain) before go-live.

## Drill log

| Date | Done by | Backup | Restore | Size | Notes |
|---|---|---|---|---|---|
| | | | | | |
