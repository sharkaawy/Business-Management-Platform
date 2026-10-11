# Rollback runbook (R27, RC-16)

Rehearse this once on Staging before the first production release, with a release that is deliberately broken (for example one whose `/health/ready` fails). Write the times in the log at the end.

Migrations only go forward. Going back therefore means putting the old **files** back and, only when the old code cannot work on the new database, putting the old **database** back from the backup `Deploy-Release.ps1` took first. Putting the database back loses everything entered after that backup.

## Which one do I need?

| What happened | Do |
|---|---|
| `Deploy-Release.ps1` stopped at step 4: **the migration failed** | Section 2 |
| The sites did not become ready after the copy (script exit code 3): files already put back automatically | Section 3 |
| The release went live, then a fault shows up | Section 1 first (files only); Section 3 if the data is also wrong |
| The database is damaged or wrong whatever the release | `backup-restore.md`, point-in-time restore |

## 1. Files only (the new release is faulty, the data is fine)

Works when the migrations of the new release only add things the old code ignores (new tables, new nullable columns), which is how migrations are written here.

```powershell
.\deploy\Rollback-Release.ps1 -Snapshot D:\BMP\backups\files-pre-<version>-<stamp>
```

Check `/health/ready` of both sites. The old release now runs on the new schema; plan the fix as a new release, do not leave it like this for long.

## 2. The migration failed

The script left the old files in place and the sites **offline**. Each migration runs in its own transaction, so the database holds either the old schema or the schema up to the last migration that succeeded.

1. Read the error the bundle printed. Fix the cause if it is environmental (permissions, a lock, disk).
2. If the bundle failed on its **first** migration, nothing was applied: remove `app_offline.htm` from both sites, start the Jobs service, and the old release is running again.
3. If some migrations were applied, either run the bundle again after fixing the cause (it continues where it stopped), or restore the pre-deploy backup (Section 3, with `-RestoreDatabase`) and bring the sites back.

## 3. Files and database (the old code needs the old schema, or the data is wrong)

```powershell
.\deploy\Rollback-Release.ps1 -Snapshot D:\BMP\backups\files-pre-<version>-<stamp> `
    -RestoreDatabase -Backup D:\BMP\backups\BMP_DB-pre-<version>-<stamp>.bak -Server . -Database BMP_DB
```

It verifies the backup, takes the database to single-user, restores over it, and brings it back to multi-user. It asks for confirmation first. Afterwards:

- run the three permission scripts again if the database user was recreated (`first-deploy.md` step 1);
- check `/health/ready`, sign in, open the stock reconciliation page;
- tell the owners what time the data goes back to, so they re-enter the invoices and payments made since. Online payments made since may exist at the provider only: compare with the provider's list and record them again.

## 4. Communication

Before: tell the owners the time of the release and that the system is read-only for a few minutes. After a rollback: tell them it happened, the time the data goes back to (Section 3), and when the next attempt is.

## Rehearsal log

| Date | Environment | Done by | Section tried | Time to be working again | Notes |
|---|---|---|---|---|---|
| | | | | | |
