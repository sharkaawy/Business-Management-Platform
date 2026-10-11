-- AUD-1: the audit log is append-only.
-- The trigger audit.TR_AuditLog_AppendOnly (created by the migrations) rejects UPDATE and DELETE for everyone.
-- This script is the second guard: run it once per environment, as a database owner, with the application's login.
--
--   sqlcmd -S <server> -d <database> -v AppUser="<application database user>" -i audit-log-permissions.sql
--
-- Re-running is safe. The application only ever inserts audit entries.

DENY UPDATE, DELETE ON OBJECT::audit.AuditLog TO [$(AppUser)];
GO

-- Check: both lines must show DENY for the application user.
SELECT p.name AS principal, pr.permission_name, pr.state_desc
FROM sys.database_permissions pr
JOIN sys.database_principals p ON p.principal_id = pr.grantee_principal_id
WHERE pr.major_id = OBJECT_ID('audit.AuditLog') AND pr.permission_name IN ('UPDATE', 'DELETE') AND p.name = '$(AppUser)';
GO
