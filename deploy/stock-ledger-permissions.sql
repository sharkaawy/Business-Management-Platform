-- STK-3, plan 4.4: the stock ledger is append-only.
-- The trigger inventory.TR_StockMovement_AppendOnly (created by the migrations) rejects UPDATE and DELETE for everyone.
-- This script is the second guard: run it once per environment, as a database owner, with the application's login.
--
--   sqlcmd -S <server> -d <database> -v AppUser="<application database user>" -i stock-ledger-permissions.sql
--
-- Re-running is safe. The application user never needs UPDATE or DELETE on the ledger: corrections are reversal movements.

DENY UPDATE, DELETE ON OBJECT::inventory.StockMovement TO [$(AppUser)];
GO

-- Check: both lines must show DENY for the application user.
SELECT p.name AS principal, pr.permission_name, pr.state_desc
FROM sys.database_permissions pr
JOIN sys.database_principals p ON p.principal_id = pr.grantee_principal_id
WHERE pr.major_id = OBJECT_ID('inventory.StockMovement') AND pr.permission_name IN ('UPDATE', 'DELETE') AND p.name = '$(AppUser)';
GO
