; BMP: installer for a single Windows machine (Inno Setup 6.3 or later).
;
;   ISCC.exe /DAppVersion=1.0.2 /DPublishDir=..\artifacts\standalone\publish bmp.iss
;
; What it does: copies the self-contained program to Program Files, asks where SQL Server is, writes the settings to
; %ProgramData%\BMP, registers the Windows service "BMP" (starts with the machine, restarts after a failure), adds the Start menu
; icon that opens the browser, and optionally opens the firewall for other computers on the network.
; The data (settings, accounts file, logs, attachments) lives in %ProgramData%\BMP and survives an upgrade or an uninstall.
;
; Silent install (for scripts and the CI check):
;   BMP-Setup.exe /VERYSILENT /SUPPRESSMSGBOXES /SERVER=.\SQLEXPRESS /DATABASE=BMP_Demo /AUTH=windows /NETWORK=1
;   /AUTH=sql /SQLUSER=... /SQLPASSWORD=...  chooses a SQL Server login instead of Windows authentication.

#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#ifndef PublishDir
  #define PublishDir "..\artifacts\standalone\publish"
#endif
#define ServiceName "BMP"
#define Port "5080"

[Setup]
AppId={{6F2C9A41-3B7D-4E58-9C1A-7D5E0B8F2A63}
AppName=BMP Business Management Platform
AppVersion={#AppVersion}
AppPublisher=BMP
DefaultDirName={autopf}\BMP
DefaultGroupName=BMP
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
Compression=lzma2/max
SolidCompression=yes
OutputDir=..\artifacts\installer
OutputBaseFilename=BMP-Setup-{#AppVersion}
SetupIconFile=..\src\Bmp.Standalone\bmp.ico
UninstallDisplayIcon={app}\Bmp.Standalone.exe
WizardStyle=modern
CloseApplications=no
SetupLogging=yes
UsePreviousAppDir=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Create a desktop icon / إنشاء أيقونة على سطح المكتب"; Flags: unchecked

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Excludes: "*.pdb,appsettings.Development.json,Start-BMP.cmd,README.txt,web.config,HOSTING-PLESK.txt,bmp.settings.example.json,bmp.settings.hosted.example.json,bmp.settings.json,machine-secrets.json"; Flags: recursesubdirs createallsubdirs ignoreversion
Source: "Open-BMP.ps1"; DestDir: "{app}"; Flags: ignoreversion

[Dirs]
Name: "{commonappdata}\BMP"
Name: "{group}"

[INI]
Filename: "{group}\BMP.url"; Section: "InternetShortcut"; Key: "URL"; String: "http://localhost:{#Port}"
Filename: "{group}\BMP.url"; Section: "InternetShortcut"; Key: "IconFile"; String: "{app}\Bmp.Standalone.exe"
Filename: "{group}\BMP.url"; Section: "InternetShortcut"; Key: "IconIndex"; String: "0"
Filename: "{autodesktop}\BMP.url"; Section: "InternetShortcut"; Key: "URL"; String: "http://localhost:{#Port}"; Tasks: desktopicon
Filename: "{autodesktop}\BMP.url"; Section: "InternetShortcut"; Key: "IconFile"; String: "{app}\Bmp.Standalone.exe"; Tasks: desktopicon
Filename: "{autodesktop}\BMP.url"; Section: "InternetShortcut"; Key: "IconIndex"; String: "0"; Tasks: desktopicon

[Icons]
Name: "{group}\BMP - Data and settings folder"; Filename: "{commonappdata}\BMP"
Name: "{group}\BMP - Accounts and passwords"; Filename: "{commonappdata}\BMP\data\ACCOUNTS.txt"
Name: "{group}\Uninstall BMP"; Filename: "{uninstallexe}"

[UninstallDelete]
Type: files; Name: "{group}\BMP.url"
Type: files; Name: "{autodesktop}\BMP.url"
Type: filesandordirs; Name: "{app}"

[Run]
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File ""{app}\Open-BMP.ps1"" -Port {#Port}"; Description: "Open BMP in the browser / فتح البرنامج في المتصفح"; Flags: postinstall nowait skipifsilent runhidden

[Code]
const
  ServiceName = '{#ServiceName}';
  FirewallRule = 'BMP (TCP {#Port})';

var
  DbPage: TWizardPage;
  EdServer, EdDatabase, EdUser, EdPassword: TNewEdit;
  RbWindows, RbSql: TNewRadioButton;
  CbNetwork: TNewCheckBox;
  FreshSettings, GrantFailed: Boolean;

function SettingsFile: String;
begin
  Result := ExpandConstant('{commonappdata}\BMP\bmp.settings.json');
end;

{ ---- the Windows service ---------------------------------------------------------------------------------------------- }

function Sc(const Params: String): Integer;
var
  Code: Integer;
begin
  if not Exec(ExpandConstant('{sys}\sc.exe'), Params, '', SW_HIDE, ewWaitUntilTerminated, Code) then
    Code := -1;
  Log(Format('sc %s -> %d', [Params, Code]));
  Result := Code;
end;

function ServiceExists: Boolean;
begin
  Result := Sc('query ' + ServiceName) = 0;
end;

function ServiceStopped: Boolean;
var
  Code: Integer;
begin
  Result := Exec(ExpandConstant('{cmd}'), '/C sc query ' + ServiceName + ' | find "STOPPED" >nul', '', SW_HIDE, ewWaitUntilTerminated, Code) and (Code = 0);
end;

procedure StopBmpService;
var
  I: Integer;
begin
  if not ServiceExists then
    Exit;
  Sc('stop ' + ServiceName);
  for I := 1 to 60 do
  begin
    if ServiceStopped then
      Break;
    Sleep(1000);
  end;
end;

procedure InstallService;
var
  Exe, Common: String;
begin
  Exe := ExpandConstant('{app}\Bmp.Standalone.exe');
  Common := ' binPath= "\"' + Exe + '\"" start= delayed-auto DisplayName= "BMP Business Management Platform"';
  if ServiceExists then
    Sc('config ' + ServiceName + Common)
  else
    Sc('create ' + ServiceName + Common);
  Sc('description ' + ServiceName + ' "BMP: web screens, API and background jobs in one service. Open http://localhost:{#Port}"');
  Sc('failure ' + ServiceName + ' reset= 86400 actions= restart/5000/restart/5000/restart/60000');
end;

procedure RunHidden(const FileName, Params: String);
var
  Code: Integer;
begin
  if not Exec(FileName, Params, '', SW_HIDE, ewWaitUntilTerminated, Code) then
    Code := -1;
  Log(Format('%s %s -> %d', [FileName, Params, Code]));
end;

procedure RemoveFirewallRule;
begin
  RunHidden(ExpandConstant('{sys}\netsh.exe'), 'advfirewall firewall delete rule name="' + FirewallRule + '"');
end;

procedure OpenFirewall;
begin
  RemoveFirewallRule;
  RunHidden(ExpandConstant('{sys}\netsh.exe'),
    'advfirewall firewall add rule name="' + FirewallRule + '" dir=in action=allow protocol=TCP localport={#Port} profile=private,domain');
end;

{ ---- SQL Server ------------------------------------------------------------------------------------------------------- }

{ The service runs as Local System. With Windows authentication that account needs a SQL Server login that may create the database;
  this runs as the person installing (who normally administers the SQL Server on this machine) and says so when it cannot. }
procedure GrantSqlAccess;
var
  SqlFile, Server, Db: String;
  Code: Integer;
  Done: Boolean;
begin
  SqlFile := ExpandConstant('{tmp}\bmp-grant.sql');
  Db := Trim(EdDatabase.Text);
  StringChangeEx(Db, '''', '''''', True);
  { The login may create a database; when the database already exists (made earlier by the person installing, say) the login must also be a user of it,
    or the service cannot open it and would try to create it again. A failure here (database offline, say) must not undo the server-level grant. }
  SaveStringToFile(SqlFile,
    'IF NOT EXISTS (SELECT 1 FROM sys.server_principals WHERE name = N''NT AUTHORITY\SYSTEM'') CREATE LOGIN [NT AUTHORITY\SYSTEM] FROM WINDOWS;' + #13#10 +
    'ALTER SERVER ROLE [dbcreator] ADD MEMBER [NT AUTHORITY\SYSTEM];' + #13#10 +
    'BEGIN TRY' + #13#10 +
    '  DECLARE @db sysname = N''' + Db + ''';' + #13#10 +
    '  IF DB_ID(@db) IS NOT NULL' + #13#10 +
    '  BEGIN' + #13#10 +
    '    DECLARE @sql nvarchar(max) = N''USE '' + QUOTENAME(@db) + N''; ' +
      'IF NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE name = N''''NT AUTHORITY\SYSTEM'''') CREATE USER [NT AUTHORITY\SYSTEM] FOR LOGIN [NT AUTHORITY\SYSTEM]; ' +
      'ALTER ROLE [db_owner] ADD MEMBER [NT AUTHORITY\SYSTEM];'';' + #13#10 +
    '    EXEC (@sql);' + #13#10 +
    '  END' + #13#10 +
    'END TRY' + #13#10 +
    'BEGIN CATCH' + #13#10 +
    '  PRINT ERROR_MESSAGE();' + #13#10 +
    'END CATCH' + #13#10, False);
  Server := Trim(EdServer.Text);
  { -C (trust the server certificate) is needed by recent sqlcmd and unknown to old ones: try with it, then without. }
  Done := Exec(ExpandConstant('{cmd}'), '/C sqlcmd -S "' + Server + '" -E -C -b -i "' + SqlFile + '"', '', SW_HIDE, ewWaitUntilTerminated, Code) and (Code = 0);
  if not Done then
    Done := Exec(ExpandConstant('{cmd}'), '/C sqlcmd -S "' + Server + '" -E -b -i "' + SqlFile + '"', '', SW_HIDE, ewWaitUntilTerminated, Code) and (Code = 0);
  Log('Grant SQL access to NT AUTHORITY\SYSTEM: ' + IntToStr(Code));
  if not Done then
    GrantFailed := True;
end;

function JsonEscape(const S: String): String;
begin
  Result := S;
  StringChangeEx(Result, '\', '\\', True);
  StringChangeEx(Result, '"', '\"', True);
end;

function BuildConnectionString: String;
begin
  Result := 'Server=' + Trim(EdServer.Text) + ';Database=' + Trim(EdDatabase.Text) + ';';
  if RbWindows.Checked then
    Result := Result + 'Trusted_Connection=True;'
  else
    Result := Result + 'User Id=' + Trim(EdUser.Text) + ';Password=' + EdPassword.Text + ';';
  Result := Result + 'Encrypt=False;TrustServerCertificate=True';
end;

procedure WriteSettings;
var
  Lines: TArrayOfString;
  Listen: String;
  Code: Integer;
begin
  if CbNetwork.Checked then
    Listen := 'http://0.0.0.0:{#Port}'
  else
    Listen := 'http://localhost:{#Port}';
  SetArrayLength(Lines, 8);
  Lines[0] := '{';
  Lines[1] := '  "ConnectionStrings": { "DefaultConnection": "' + JsonEscape(BuildConnectionString) + '" },';
  Lines[2] := '  "Kestrel": { "Endpoints": { "Http": { "Url": "' + Listen + '" } } },';
  Lines[3] := '  "Standalone": {';
  Lines[4] := '    "SeedDemoData": true,';
  Lines[5] := '    "OpenBrowser": false';
  Lines[6] := '  }';
  Lines[7] := '}';
  SaveStringsToUTF8File(SettingsFile, Lines, False);
  { A SQL Server password is in this file: only administrators and the service (Local System) may read it. }
  if RbSql.Checked then
    Exec(ExpandConstant('{sys}\icacls.exe'), '"' + SettingsFile + '" /inheritance:r /grant:r *S-1-5-32-544:F *S-1-5-18:F', '', SW_HIDE, ewWaitUntilTerminated, Code);
end;

{ ---- the wizard page -------------------------------------------------------------------------------------------------- }

function MakeLabel(Page: TWizardPage; const Caption: String; Top, Height: Integer): TNewStaticText;
begin
  Result := TNewStaticText.Create(Page);
  Result.Parent := Page.Surface;
  Result.Left := 0;
  Result.Top := Top;
  Result.Width := Page.SurfaceWidth;
  Result.Height := Height;
  Result.AutoSize := False;
  Result.WordWrap := True;
  Result.Caption := Caption;
end;

function MakeEdit(Page: TWizardPage; Top, Width: Integer; const Text: String): TNewEdit;
begin
  Result := TNewEdit.Create(Page);
  Result.Parent := Page.Surface;
  Result.Left := 0;
  Result.Top := Top;
  Result.Width := Width;
  Result.Text := Text;
end;

procedure AuthChanged(Sender: TObject);
begin
  EdUser.Enabled := RbSql.Checked;
  EdPassword.Enabled := RbSql.Checked;
end;

procedure InitializeWizard;
var
  Half: Integer;
  PasswordLabel: TNewStaticText;
begin
  FreshSettings := not FileExists(SettingsFile);

  DbPage := CreateCustomPage(wpSelectDir, 'SQL Server / قاعدة البيانات',
    'BMP stores its data in a SQL Server database. It is created on first start. / يخزّن البرنامج بياناته في SQL Server وتُنشأ القاعدة عند أول تشغيل.');
  Half := (DbPage.SurfaceWidth - 16) div 2;

  MakeLabel(DbPage, 'SQL Server (server\instance) / خادم SQL', 0, 14);
  EdServer := MakeEdit(DbPage, 16, DbPage.SurfaceWidth, ExpandConstant('{param:SERVER|.\SQLEXPRESS}'));

  MakeLabel(DbPage, 'Database name / اسم قاعدة البيانات', 46, 14);
  EdDatabase := MakeEdit(DbPage, 62, DbPage.SurfaceWidth, ExpandConstant('{param:DATABASE|BMP_Demo}'));

  RbWindows := TNewRadioButton.Create(DbPage);
  RbWindows.Parent := DbPage.Surface;
  RbWindows.Top := 96;
  RbWindows.Width := DbPage.SurfaceWidth;
  RbWindows.Caption := 'Windows authentication / مصادقة ويندوز';
  RbWindows.OnClick := @AuthChanged;

  RbSql := TNewRadioButton.Create(DbPage);
  RbSql.Parent := DbPage.Surface;
  RbSql.Top := 118;
  RbSql.Width := DbPage.SurfaceWidth;
  RbSql.Caption := 'SQL Server login / حساب SQL';
  RbSql.OnClick := @AuthChanged;

  MakeLabel(DbPage, 'User / المستخدم', 144, 14);
  EdUser := MakeEdit(DbPage, 160, Half, ExpandConstant('{param:SQLUSER|}'));
  EdPassword := MakeEdit(DbPage, 160, Half, ExpandConstant('{param:SQLPASSWORD|}'));
  EdPassword.Left := Half + 16;
  EdPassword.PasswordChar := '*';
  PasswordLabel := MakeLabel(DbPage, 'Password / كلمة المرور', 144, 14);
  PasswordLabel.Left := Half + 16;
  PasswordLabel.Width := Half;

  MakeLabel(DbPage,
    'Windows authentication: the service runs as Local System, so the installer gives that account the right to create the database ' +
    '(it needs sqlcmd and an administrator of this SQL Server).',
    192, 42);

  CbNetwork := TNewCheckBox.Create(DbPage);
  CbNetwork.Parent := DbPage.Surface;
  CbNetwork.Top := 242;
  CbNetwork.Width := DbPage.SurfaceWidth;
  CbNetwork.Caption := 'Let other computers on the network open BMP (TCP {#Port}) / السماح لأجهزة الشبكة بالدخول';
  CbNetwork.Checked := ExpandConstant('{param:NETWORK|0}') = '1';

  RbSql.Checked := CompareText(ExpandConstant('{param:AUTH|windows}'), 'sql') = 0;
  RbWindows.Checked := not RbSql.Checked;
  AuthChanged(nil);
end;

function ShouldSkipPage(PageID: Integer): Boolean;
begin
  { An upgrade keeps the settings it finds. }
  Result := (PageID = DbPage.ID) and not FreshSettings;
end;

function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := True;
  if CurPageID <> DbPage.ID then
    Exit;
  if (Trim(EdServer.Text) = '') or (Trim(EdDatabase.Text) = '') then
  begin
    MsgBox('Enter the SQL Server and the database name. / أدخل الخادم واسم القاعدة.', mbError, MB_OK);
    Result := False;
  end
  else if RbSql.Checked and ((Trim(EdUser.Text) = '') or (EdPassword.Text = '')) then
  begin
    MsgBox('Enter the SQL Server user and password. / أدخل المستخدم وكلمة المرور.', mbError, MB_OK);
    Result := False;
  end
  else if RbSql.Checked and ((Pos(';', EdUser.Text + EdPassword.Text) > 0) or (Pos('"', EdUser.Text + EdPassword.Text) > 0)) then
  begin
    MsgBox('The user and the password cannot contain ; or ". / لا يجوز أن تحتوي على ; أو ".', mbError, MB_OK);
    Result := False;
  end;
end;

{ ---- install and uninstall -------------------------------------------------------------------------------------------- }

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  StopBmpService;
  Result := '';
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep <> ssPostInstall then
    Exit;
  if FreshSettings then
  begin
    WriteSettings;
    if CbNetwork.Checked then
      OpenFirewall;
    if RbWindows.Checked then
      GrantSqlAccess;
  end;
  InstallService;
  Sc('start ' + ServiceName);
  if GrantFailed then
    SuppressibleMsgBox(
      'BMP is installed, but the installer could not give the service access to SQL Server.' + #13#10 + #13#10 +
      'In SQL Server Management Studio run:' + #13#10 +
      '  CREATE LOGIN [NT AUTHORITY\SYSTEM] FROM WINDOWS;' + #13#10 +
      '  ALTER SERVER ROLE [dbcreator] ADD MEMBER [NT AUTHORITY\SYSTEM];' + #13#10 +
      '  (and, if the database already exists: USE [name]; CREATE USER [NT AUTHORITY\SYSTEM] FOR LOGIN [NT AUTHORITY\SYSTEM]; ALTER ROLE db_owner ADD MEMBER [NT AUTHORITY\SYSTEM];)' + #13#10 + #13#10 +
      'then restart the service (Restart-Service BMP). Or edit ' + SettingsFile + ' to use a SQL Server login.',
      mbInformation, MB_OK, IDOK);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then
  begin
    StopBmpService;
    Sc('delete ' + ServiceName);
    RemoveFirewallRule;
  end
  else if CurUninstallStep = usPostUninstall then
  begin
    if not UninstallSilent then
      MsgBox('BMP was removed. Its settings, accounts file and logs are kept in ' + ExpandConstant('{commonappdata}\BMP') +
        ', and the database was not touched.', mbInformation, MB_OK);
  end;
end;
