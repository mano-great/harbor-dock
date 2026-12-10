param([string]$DockBinary = (Join-Path $PSScriptRoot 'HarborDock.exe'))

$ErrorActionPreference = 'Stop'
$binary = Get-Item -LiteralPath $DockBinary
if ($binary.PSIsContainer) { throw 'Provide the compiled HarborDock.exe.' }

$package = Join-Path $PSScriptRoot 'HarborDock-Setup.msi'
$staging = Join-Path ([IO.Path]::GetTempPath()) ('HarborDock-Setup-' + [guid]::NewGuid())
New-Item -ItemType Directory -Path $staging | Out-Null
$msi = Join-Path $staging 'HarborDock.msi'
$cab = Join-Path $staging 'HarborDock.cab'
$installer = $database = $summary = $view = $record = $null

function Invoke-MsiSql([string]$Sql) {
    $query = $database.OpenView($Sql)
    try { $query.Execute(); $query.Close() }
    finally { [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($query) }
}

try {
    $payload = Join-Path $staging 'DockExe'
    Copy-Item -LiteralPath $binary.FullName -Destination $payload
    & makecab.exe /D CompressionType=MSZIP $payload $cab | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Could not compress Harbor Dock.' }

    $installer = New-Object -ComObject WindowsInstaller.Installer
    $database = $installer.OpenDatabase($msi, 3)
    $tables = @(
        'CREATE TABLE `Property` (`Property` CHAR(72) NOT NULL, `Value` CHAR(0) LOCALIZABLE PRIMARY KEY `Property`)'
        'CREATE TABLE `Directory` (`Directory` CHAR(72) NOT NULL, `Directory_Parent` CHAR(72), `DefaultDir` CHAR(255) NOT NULL LOCALIZABLE PRIMARY KEY `Directory`)'
        'CREATE TABLE `Component` (`Component` CHAR(72) NOT NULL, `ComponentId` CHAR(38), `Directory_` CHAR(72) NOT NULL, `Attributes` SHORT NOT NULL, `Condition` CHAR(255), `KeyPath` CHAR(72) PRIMARY KEY `Component`)'
        'CREATE TABLE `Feature` (`Feature` CHAR(38) NOT NULL, `Feature_Parent` CHAR(38), `Title` CHAR(64) LOCALIZABLE, `Description` CHAR(255) LOCALIZABLE, `Display` SHORT, `Level` SHORT NOT NULL, `Directory_` CHAR(72), `Attributes` SHORT NOT NULL PRIMARY KEY `Feature`)'
        'CREATE TABLE `FeatureComponents` (`Feature_` CHAR(38) NOT NULL, `Component_` CHAR(72) NOT NULL PRIMARY KEY `Feature_`, `Component_`)'
        'CREATE TABLE `File` (`File` CHAR(72) NOT NULL, `Component_` CHAR(72) NOT NULL, `FileName` CHAR(255) NOT NULL LOCALIZABLE, `FileSize` LONG NOT NULL, `Version` CHAR(72), `Language` CHAR(20), `Attributes` SHORT, `Sequence` SHORT NOT NULL PRIMARY KEY `File`)'
        'CREATE TABLE `Media` (`DiskId` SHORT NOT NULL, `LastSequence` SHORT NOT NULL, `DiskPrompt` CHAR(64) LOCALIZABLE, `Cabinet` CHAR(255), `VolumeLabel` CHAR(32), `Source` CHAR(72) PRIMARY KEY `DiskId`)'
        'CREATE TABLE `Registry` (`Registry` CHAR(72) NOT NULL, `Root` SHORT NOT NULL, `Key` CHAR(255) NOT NULL LOCALIZABLE, `Name` CHAR(255) LOCALIZABLE, `Value` CHAR(0) LOCALIZABLE, `Component_` CHAR(72) NOT NULL PRIMARY KEY `Registry`)'
        'CREATE TABLE `Shortcut` (`Shortcut` CHAR(72) NOT NULL, `Directory_` CHAR(72) NOT NULL, `Name` CHAR(128) NOT NULL LOCALIZABLE, `Component_` CHAR(72) NOT NULL, `Target` CHAR(72) NOT NULL, `Arguments` CHAR(255), `Description` CHAR(255) LOCALIZABLE, `Hotkey` SHORT, `Icon_` CHAR(72), `IconIndex` SHORT, `ShowCmd` SHORT, `WkDir` CHAR(72) PRIMARY KEY `Shortcut`)'
        'CREATE TABLE `Upgrade` (`UpgradeCode` CHAR(38) NOT NULL, `VersionMin` CHAR(20), `VersionMax` CHAR(20), `Language` CHAR(255), `Attributes` LONG NOT NULL, `Remove` CHAR(255), `ActionProperty` CHAR(72) NOT NULL PRIMARY KEY `UpgradeCode`, `VersionMin`, `VersionMax`, `Language`, `Attributes`)'
        'CREATE TABLE `InstallExecuteSequence` (`Action` CHAR(72) NOT NULL, `Condition` CHAR(255), `Sequence` SHORT PRIMARY KEY `Action`)'
    )
    foreach ($table in $tables) { Invoke-MsiSql $table }

    $properties = @{
        ProductCode = '{24F9980B-A0A5-4F64-A00C-9F8D5C1C6938}'
        UpgradeCode = '{B2947447-FC15-400F-8BA5-9627244AAC22}'
        ProductName = 'Harbor Dock'
        ProductVersion = '1.0.13'
        ProductLanguage = '1033'
        Manufacturer = 'Harbor Dock'
        ARPNOMODIFY = '1'
        MSIDISABLERMRESTART = '1'
        SecureCustomProperties = 'HARBOROLDVERSIONS'
    }
    foreach ($key in $properties.Keys) {
        Invoke-MsiSql ('INSERT INTO `Property` (`Property`,`Value`) VALUES (''{0}'',''{1}'')' -f $key,$properties[$key])
    }
    $rows = @(
        'INSERT INTO `Directory` (`Directory`,`DefaultDir`) VALUES (''TARGETDIR'',''SourceDir'')'
        'INSERT INTO `Directory` (`Directory`,`Directory_Parent`,`DefaultDir`) VALUES (''LocalAppDataFolder'',''TARGETDIR'',''.'')'
        'INSERT INTO `Directory` (`Directory`,`Directory_Parent`,`DefaultDir`) VALUES (''INSTALLDIR'',''LocalAppDataFolder'',''HARBORDK|Harbor Dock'')'
        'INSERT INTO `Directory` (`Directory`,`Directory_Parent`,`DefaultDir`) VALUES (''ProgramMenuFolder'',''TARGETDIR'',''.'')'
        'INSERT INTO `Component` (`Component`,`ComponentId`,`Directory_`,`Attributes`,`KeyPath`) VALUES (''DockComponent'',''{EA211F3F-6EFE-4061-9443-55B142755648}'',''INSTALLDIR'',4,''InstalledLocation'')'
        'INSERT INTO `Registry` (`Registry`,`Root`,`Key`,`Name`,`Value`,`Component_`) VALUES (''InstalledLocation'',1,''Software\HarborDock'',''InstallLocation'',''[INSTALLDIR]'',''DockComponent'')'
        'INSERT INTO `Registry` (`Registry`,`Root`,`Key`,`Name`,`Value`,`Component_`) VALUES (''DockSignIn'',1,''Software\Microsoft\Windows\CurrentVersion\Run'',''Harbor Dock'',''"[#DockExe]"'',''DockComponent'')'
        'INSERT INTO `Feature` (`Feature`,`Title`,`Display`,`Level`,`Attributes`) VALUES (''DockFeature'',''Harbor Dock'',1,1,0)'
        'INSERT INTO `FeatureComponents` (`Feature_`,`Component_`) VALUES (''DockFeature'',''DockComponent'')'
        ('INSERT INTO `File` (`File`,`Component_`,`FileName`,`FileSize`,`Attributes`,`Sequence`) VALUES (''DockExe'',''DockComponent'',''HARBORDK.EXE|HarborDock.exe'',{0},512,1)' -f $binary.Length)
        'INSERT INTO `Media` (`DiskId`,`LastSequence`,`Cabinet`) VALUES (1,1,''#HarborDock.cab'')'
        'INSERT INTO `Shortcut` (`Shortcut`,`Directory_`,`Name`,`Component_`,`Target`,`Description`,`WkDir`) VALUES (''DockStartMenu'',''ProgramMenuFolder'',''HARBORDK|Harbor Dock'',''DockComponent'',''[#DockExe]'',''Open Harbor Dock'',''INSTALLDIR'')'
        ('INSERT INTO `Upgrade` (`UpgradeCode`,`VersionMax`,`Attributes`,`ActionProperty`) VALUES (''{0}'',''{1}'',0,''HARBOROLDVERSIONS'')' -f $properties.UpgradeCode,$properties.ProductVersion)
    )
    foreach ($row in $rows) { Invoke-MsiSql $row }

    $sequence = [ordered]@{
        FindRelatedProducts=25; CostInitialize=800; FileCost=900; CostFinalize=1000; InstallValidate=1400
        InstallInitialize=1500; RemoveExistingProducts=1510; ProcessComponents=1600; UnpublishFeatures=1800; RemoveRegistryValues=2600
        RemoveShortcuts=3200; RemoveFiles=3500; RemoveFolders=3600
        InstallFiles=4000; CreateShortcuts=4500; WriteRegistryValues=5000
        RegisterUser=6000; RegisterProduct=6100; PublishFeatures=6300
        PublishProduct=6400; InstallFinalize=6600
    }
    foreach ($action in $sequence.Keys) {
        Invoke-MsiSql ('INSERT INTO `InstallExecuteSequence` (`Action`,`Sequence`) VALUES (''{0}'',{1})' -f $action,$sequence[$action])
    }

    $view = $database.OpenView('INSERT INTO `_Streams` (`Name`,`Data`) VALUES (?,?)')
    $record = $installer.CreateRecord(2)
    $record.StringData(1) = 'HarborDock.cab'
    $record.SetStream(2,$cab)
    $view.Execute($record)
    $view.Close()

    $summary = $database.SummaryInformation(9)
    $summary.Property(2) = 'Harbor Dock Setup'
    $summary.Property(3) = 'Harbor Dock'
    $summary.Property(4) = 'Harbor Dock'
    $summary.Property(7) = 'Intel;1033'
    $summary.Property(9) = [guid]::NewGuid().ToString('B').ToUpperInvariant()
    $summary.Property(14) = 200
    $summary.Property(15) = 10
    $summary.Persist()
    $database.Commit()
    foreach ($item in $summary,$record,$view,$database) { [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($item) }
    $summary = $record = $view = $database = $null
    Copy-Item -LiteralPath $msi -Destination $package -Force
    Get-Item -LiteralPath $package
}
finally {
    foreach ($item in $summary,$record,$view,$database,$installer) {
        if ($null -ne $item) { [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($item) }
    }
    foreach ($name in 'DockExe','HarborDock.msi','HarborDock.cab') {
        $path=Join-Path $staging $name
        if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path }
    }
    Remove-Item -LiteralPath $staging
}


