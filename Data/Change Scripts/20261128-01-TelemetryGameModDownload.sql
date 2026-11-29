-- Where x360ce downloads each mod a telemetry game needs, and which of the download's files Install copies into the game's folder.
-- The games are started as usual, so their launch arguments go, and so do the Script Hook V loader rows: the loader is one of Script Hook V's InstallFiles.
-- Safe to run again: each column is added or dropped only when it is missing or there, and the rows are deleted and set each time.
-- Run: sqlcmd -S localhost -E -C -f 65001 -d x360ce -b -i "20261128-01-TelemetryGameModDownload.sql"
IF COL_LENGTH(N'[x360ce].[TelemetryGameMod]', N'DownloadFile') IS NULL
ALTER TABLE [x360ce].[TelemetryGameMod] ADD [DownloadFile] NVARCHAR (256) CONSTRAINT [DF_TelemetryGameMod_DownloadFile] DEFAULT ('') NOT NULL;
GO
IF COL_LENGTH(N'[x360ce].[TelemetryGameMod]', N'InstallFiles') IS NULL
ALTER TABLE [x360ce].[TelemetryGameMod] ADD [InstallFiles] NVARCHAR (1024) CONSTRAINT [DF_TelemetryGameMod_InstallFiles] DEFAULT ('') NOT NULL;
GO
IF OBJECT_ID(N'[x360ce].[DF_TelemetryGame_LaunchArguments]', N'D') IS NOT NULL
ALTER TABLE [x360ce].[TelemetryGame] DROP CONSTRAINT [DF_TelemetryGame_LaunchArguments];
GO
IF COL_LENGTH(N'[x360ce].[TelemetryGame]', N'LaunchArguments') IS NOT NULL
ALTER TABLE [x360ce].[TelemetryGame] DROP COLUMN [LaunchArguments];
GO
DELETE FROM [x360ce].[TelemetryGameMod] WHERE [TelemetryGameModId] IN ('5ed69562-8b19-5f7d-afcb-b71bdd0a4c3e', '98a4aec0-ca33-5fe6-b27c-94074f95ef24');
GO
UPDATE m SET
    [ModOrder]      = v.[ModOrder],
    [Name]          = v.[Name],
    [DetectFile]    = v.[DetectFile],
    [DetectProduct] = v.[DetectProduct],
    [Url]           = v.[Url],
    [DownloadFile]  = v.[DownloadFile],
    [InstallFiles]  = v.[InstallFiles]
FROM [x360ce].[TelemetryGameMod] AS m
INNER JOIN (VALUES
    (CAST('0f123563-1e3a-5444-a406-c2c31a5594b0' AS UNIQUEIDENTIFIER), 1, N'Script Hook V', N'ScriptHookV.dll', N'', N'https://www.dev-c.com/gtav/scripthookv/', N'^ScriptHookV_[0-9.]+_[0-9.]+\.zip$', N'bin/ScriptHookV.dll;bin/dinput8.dll;bin/args.txt'),
    (CAST('eb357ab4-e43a-5f60-9f7f-5bf45507380d' AS UNIQUEIDENTIFIER), 2, N'Community Script Hook V .NET 3', N'ScriptHookVDotNet3.dll', N'', N'https://github.com/scripthookvdotnet/scripthookvdotnet/releases', N'^ScriptHookVDotNet\.zip$', N'ScriptHookVDotNet.asi;ScriptHookVDotNet.ini;ScriptHookVDotNet2.dll;ScriptHookVDotNet3.dll'),
    (CAST('57ffe45b-2b63-50fc-8946-9f0b5c889c45' AS UNIQUEIDENTIFIER), 1, N'Script Hook V', N'ScriptHookV.dll', N'', N'https://www.dev-c.com/gtav/scripthookv/', N'^ScriptHookV_[0-9.]+_[0-9.]+\.zip$', N'bin/ScriptHookV.dll;bin/xinput1_4.dll;bin/args.txt'),
    (CAST('4bca658e-ef57-57ca-942f-f439bb889632' AS UNIQUEIDENTIFIER), 2, N'Script Hook V .NET Enhanced', N'ScriptHookVDotNet.asi', N'Enhanced', N'https://github.com/Chiheb-Bacha/ScriptHookVDotNetEnhanced/releases', N'^ScriptHookVDotNetEnhanced-v[0-9.]+\.zip$', N'ScriptHookVDotNet.asi;ScriptHookVDotNet.ini;ScriptHookVDotNet2.dll;ScriptHookVDotNet3.dll;MinHook.x64.dll')
) AS v ([TelemetryGameModId], [ModOrder], [Name], [DetectFile], [DetectProduct], [Url], [DownloadFile], [InstallFiles])
    ON m.[TelemetryGameModId] = v.[TelemetryGameModId];
GO
