-- PAY-6, PAY-7, plan 7.2: the cash book and the payment allocations are append-only.
-- The triggers finance.TR_AccountTransaction_AppendOnly and finance.TR_PaymentAllocation_AppendOnly (created by the migrations)
-- reject UPDATE and DELETE for everyone. This script is the second guard: run it once per environment, as a database owner,
-- with the application's login.
--
--   sqlcmd -S <server> -d <database> -v AppUser="<application database user>" -i ledger-permissions-finance.sql
--
-- Re-running is safe. The application user never needs UPDATE or DELETE on these tables: a correction is a reversing entry.

DENY UPDATE, DELETE ON OBJECT::finance.AccountTransaction TO [$(AppUser)];
DENY UPDATE, DELETE ON OBJECT::finance.PaymentAllocation TO [$(AppUser)];
GO

-- Check: four lines must show DENY for the application user (UPDATE and DELETE on each table).
SELECT OBJECT_NAME(pr.major_id) AS [table], p.name AS principal, pr.permission_name, pr.state_desc
FROM sys.database_permissions pr
JOIN sys.database_principals p ON p.principal_id = pr.grantee_principal_id
WHERE pr.major_id IN (OBJECT_ID('finance.AccountTransaction'), OBJECT_ID('finance.PaymentAllocation'))
  AND pr.permission_name IN ('UPDATE', 'DELETE') AND p.name = '$(AppUser)';
GO
