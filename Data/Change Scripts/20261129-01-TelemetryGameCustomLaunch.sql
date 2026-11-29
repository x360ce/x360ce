-- Custom launch program, command-line arguments and button label for telemetry games that need a custom start,
-- such as GTA V starting PlayGTAV.exe with -nobattleye for Story Mode without BattlEye.
-- Safe to run again: each column is added only when it is missing, and the values are set each time.
-- Run: sqlcmd -S localhost -E -C -f 65001 -d x360ce -b -i "20261129-01-TelemetryGameCustomLaunch.sql"
IF COL_LENGTH(N'[x360ce].[TelemetryGame]', N'LaunchFileName') IS NULL
ALTER TABLE [x360ce].[TelemetryGame] ADD [LaunchFileName] NVARCHAR (128) CONSTRAINT [DF_TelemetryGame_LaunchFileName] DEFAULT ('') NOT NULL;
GO
IF COL_LENGTH(N'[x360ce].[TelemetryGame]', N'LaunchArguments') IS NULL
ALTER TABLE [x360ce].[TelemetryGame] ADD [LaunchArguments] NVARCHAR (256) CONSTRAINT [DF_TelemetryGame_LaunchArguments] DEFAULT ('') NOT NULL;
GO
IF COL_LENGTH(N'[x360ce].[TelemetryGame]', N'LaunchLabel') IS NULL
ALTER TABLE [x360ce].[TelemetryGame] ADD [LaunchLabel] NVARCHAR (128) CONSTRAINT [DF_TelemetryGame_LaunchLabel] DEFAULT ('') NOT NULL;
GO
UPDATE [x360ce].[TelemetryGame]
SET [LaunchFileName]  = N'PlayGTAV.exe',
    [LaunchArguments] = N'-nobattleye',
    [LaunchLabel]     = N'Play Story Mode (no BattlEye)'
WHERE [FileName] IN (N'GTA5.exe', N'GTA5_Enhanced.exe')
  AND ([LaunchFileName] <> N'PlayGTAV.exe' OR [LaunchArguments] <> N'-nobattleye' OR [LaunchLabel] <> N'Play Story Mode (no BattlEye)');
GO
