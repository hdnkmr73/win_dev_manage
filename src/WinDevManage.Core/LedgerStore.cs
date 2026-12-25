using Microsoft.Data.Sqlite;

namespace WinDevManage.Core;

public sealed class LedgerStore : IDisposable
{
    private readonly SqliteConnection _connection;

    public LedgerStore(string databasePath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(databasePath)!);
        _connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate
        }.ToString());
        _connection.Open();
        Initialize();
    }

    public void Dispose() => _connection.Dispose();

    public IReadOnlyList<DeviceRecord> GetDevices()
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT * FROM Device ORDER BY FriendlyName, InstanceId";
        using var reader = cmd.ExecuteReader();
        var list = new List<DeviceRecord>();
        while (reader.Read())
        {
            list.Add(ReadDevice(reader));
        }

        return list;
    }

    public DeviceRecord? GetDevice(string instanceId)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT * FROM Device WHERE InstanceId = $id";
        cmd.Parameters.AddWithValue("$id", instanceId);
        using var reader = cmd.ExecuteReader();
        return reader.Read() ? ReadDevice(reader) : null;
    }

    public void UpsertDevice(DeviceRecord device)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Device (
              InstanceId, ContainerId, GroupKey, ClassName, ClassGuid, FriendlyName, Description, Manufacturer,
              HardwareIds, Enumerator, ParentId, ChildIds, Purpose, Disposition, UserProtected, ProtectionReasons,
              FirstRegisteredUtc, LastSeenPresentUtc, FirstSeenAbsentUtc, EverSeenPresent, LastInf, LastInfUnknown,
              LastProblemCode, LastProblemFetchOk, LastPresent, SerialProtected, PossibleRelatedInstanceId, IdentityConfirmed, StillRegistered)
            VALUES (
              $InstanceId, $ContainerId, $GroupKey, $ClassName, $ClassGuid, $FriendlyName, $Description, $Manufacturer,
              $HardwareIds, $Enumerator, $ParentId, $ChildIds, $Purpose, $Disposition, $UserProtected, $ProtectionReasons,
              $FirstRegisteredUtc, $LastSeenPresentUtc, $FirstSeenAbsentUtc, $EverSeenPresent, $LastInf, $LastInfUnknown,
              $LastProblemCode, $LastProblemFetchOk, $LastPresent, $SerialProtected, $PossibleRelatedInstanceId, $IdentityConfirmed, $StillRegistered)
            ON CONFLICT(InstanceId) DO UPDATE SET
              ContainerId=$ContainerId, GroupKey=$GroupKey, ClassName=$ClassName, ClassGuid=$ClassGuid,
              FriendlyName=$FriendlyName, Description=$Description, Manufacturer=$Manufacturer, HardwareIds=$HardwareIds,
              Enumerator=$Enumerator, ParentId=$ParentId, ChildIds=$ChildIds, Purpose=$Purpose, Disposition=$Disposition,
              UserProtected=$UserProtected, ProtectionReasons=$ProtectionReasons, LastSeenPresentUtc=$LastSeenPresentUtc,
              FirstSeenAbsentUtc=$FirstSeenAbsentUtc, EverSeenPresent=$EverSeenPresent, LastInf=$LastInf,
              LastInfUnknown=$LastInfUnknown, LastProblemCode=$LastProblemCode, LastProblemFetchOk=$LastProblemFetchOk,
              LastPresent=$LastPresent, SerialProtected=$SerialProtected, PossibleRelatedInstanceId=$PossibleRelatedInstanceId,
              IdentityConfirmed=$IdentityConfirmed, StillRegistered=$StillRegistered
            """;
        BindDevice(cmd, device);
        cmd.ExecuteNonQuery();
    }

    public void DeleteDevice(string instanceId)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "DELETE FROM Tag WHERE InstanceId=$id; DELETE FROM Device WHERE InstanceId=$id;";
        cmd.Parameters.AddWithValue("$id", instanceId);
        cmd.ExecuteNonQuery();
    }

    public IReadOnlyList<string> GetTags(string instanceId)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT Tag FROM Tag WHERE InstanceId=$id ORDER BY Tag";
        cmd.Parameters.AddWithValue("$id", instanceId);
        using var reader = cmd.ExecuteReader();
        var list = new List<string>();
        while (reader.Read())
        {
            list.Add(reader.GetString(0));
        }

        return list;
    }

    public IReadOnlyList<string> GetAllTagNames()
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT DISTINCT Tag FROM Tag ORDER BY Tag";
        using var reader = cmd.ExecuteReader();
        var list = new List<string>();
        while (reader.Read())
        {
            list.Add(reader.GetString(0));
        }

        return list;
    }

    public void AddTag(string instanceId, string tag)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "INSERT OR IGNORE INTO Tag(InstanceId, Tag) VALUES ($id, $tag)";
        cmd.Parameters.AddWithValue("$id", instanceId);
        cmd.Parameters.AddWithValue("$tag", tag.Trim());
        cmd.ExecuteNonQuery();
    }

    public void RemoveTag(string instanceId, string tag)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "DELETE FROM Tag WHERE InstanceId=$id AND Tag=$tag";
        cmd.Parameters.AddWithValue("$id", instanceId);
        cmd.Parameters.AddWithValue("$tag", tag);
        cmd.ExecuteNonQuery();
    }

    public long InsertScan(ScanRecord scan, IEnumerable<BindingRecord> bindings)
    {
        using var tx = _connection.BeginTransaction();
        using var cmd = _connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO Scan(StartedUtc, FinishedUtc, Success, Complete, IncompleteReason)
            VALUES ($s, $f, $ok, $c, $r);
            SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("$s", scan.StartedUtc.ToString("o"));
        cmd.Parameters.AddWithValue("$f", scan.FinishedUtc.ToString("o"));
        cmd.Parameters.AddWithValue("$ok", scan.Success ? 1 : 0);
        cmd.Parameters.AddWithValue("$c", scan.Complete ? 1 : 0);
        cmd.Parameters.AddWithValue("$r", (object?)scan.IncompleteReason ?? DBNull.Value);
        var id = (long)(cmd.ExecuteScalar() ?? 0L);

        foreach (var binding in bindings)
        {
            using var b = _connection.CreateCommand();
            b.Transaction = tx;
            b.CommandText = """
                INSERT INTO Binding(ScanId, InstanceId, Present, InfName, InfUnknown, ProblemCode, ProblemFetchOk)
                VALUES ($scan, $id, $p, $inf, $unk, $code, $ok)
                """;
            b.Parameters.AddWithValue("$scan", id);
            b.Parameters.AddWithValue("$id", binding.InstanceId);
            b.Parameters.AddWithValue("$p", binding.Present ? 1 : 0);
            b.Parameters.AddWithValue("$inf", (object?)binding.InfName ?? DBNull.Value);
            b.Parameters.AddWithValue("$unk", binding.InfUnknown ? 1 : 0);
            b.Parameters.AddWithValue("$code", (object?)binding.ProblemCode ?? DBNull.Value);
            b.Parameters.AddWithValue("$ok", binding.ProblemFetchOk ? 1 : 0);
            b.ExecuteNonQuery();
        }

        tx.Commit();
        return id;
    }

    public IReadOnlyList<ScanRecord> GetScans()
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT ScanId, StartedUtc, FinishedUtc, Success, Complete, IncompleteReason FROM Scan ORDER BY ScanId";
        using var reader = cmd.ExecuteReader();
        var list = new List<ScanRecord>();
        while (reader.Read())
        {
            list.Add(new ScanRecord
            {
                ScanId = reader.GetInt64(0),
                StartedUtc = DateTimeOffset.Parse(reader.GetString(1)),
                FinishedUtc = DateTimeOffset.Parse(reader.GetString(2)),
                Success = reader.GetInt32(3) == 1,
                Complete = reader.GetInt32(4) == 1,
                IncompleteReason = reader.IsDBNull(5) ? null : reader.GetString(5)
            });
        }

        return list;
    }

    public IReadOnlyList<BindingRecord> GetBindings()
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT ScanId, InstanceId, Present, InfName, InfUnknown, ProblemCode, ProblemFetchOk FROM Binding";
        using var reader = cmd.ExecuteReader();
        var list = new List<BindingRecord>();
        while (reader.Read())
        {
            list.Add(new BindingRecord
            {
                ScanId = reader.GetInt64(0),
                InstanceId = reader.GetString(1),
                Present = reader.GetInt32(2) == 1,
                InfName = reader.IsDBNull(3) ? null : reader.GetString(3),
                InfUnknown = reader.GetInt32(4) == 1,
                ProblemCode = reader.IsDBNull(5) ? null : (uint)reader.GetInt64(5),
                ProblemFetchOk = reader.GetInt32(6) == 1
            });
        }

        return list;
    }

    public IReadOnlyList<BindingRecord> GetBindingsForDevice(string instanceId) =>
        GetBindings().Where(b => string.Equals(b.InstanceId, instanceId, StringComparison.OrdinalIgnoreCase)).ToList();

    public void UpsertPackage(PackageRecord package)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Package(PublishedInf, Generation, OriginalFileName, ProviderName, Version, ContentHash, InBox, BootCritical, ClassName, FirstSeenUtc, LastSeenUtc)
            VALUES ($inf, $gen, $orig, $prov, $ver, $hash, $inbox, $boot, $class, $first, $last)
            ON CONFLICT(PublishedInf, Generation) DO UPDATE SET
              OriginalFileName=$orig, ProviderName=$prov, Version=$ver, ContentHash=$hash, InBox=$inbox,
              BootCritical=$boot, ClassName=$class, LastSeenUtc=$last
            """;
        cmd.Parameters.AddWithValue("$inf", package.PublishedInf);
        cmd.Parameters.AddWithValue("$gen", package.Generation);
        cmd.Parameters.AddWithValue("$orig", (object?)package.OriginalFileName ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$prov", (object?)package.ProviderName ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$ver", (object?)package.Version ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$hash", (object?)package.ContentHash ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$inbox", package.InBox ? 1 : 0);
        cmd.Parameters.AddWithValue("$boot", package.BootCritical ? 1 : 0);
        cmd.Parameters.AddWithValue("$class", (object?)package.ClassName ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$first", package.FirstSeenUtc.ToString("o"));
        cmd.Parameters.AddWithValue("$last", package.LastSeenUtc.ToString("o"));
        cmd.ExecuteNonQuery();
    }

    public IReadOnlyList<PackageRecord> GetPackages()
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT PublishedInf, Generation, OriginalFileName, ProviderName, Version, ContentHash, InBox, BootCritical, ClassName, FirstSeenUtc, LastSeenUtc FROM Package ORDER BY PublishedInf, Generation";
        using var reader = cmd.ExecuteReader();
        var list = new List<PackageRecord>();
        while (reader.Read())
        {
            list.Add(new PackageRecord
            {
                PublishedInf = reader.GetString(0),
                Generation = reader.GetInt32(1),
                OriginalFileName = reader.IsDBNull(2) ? null : reader.GetString(2),
                ProviderName = reader.IsDBNull(3) ? null : reader.GetString(3),
                Version = reader.IsDBNull(4) ? null : reader.GetString(4),
                ContentHash = reader.IsDBNull(5) ? null : reader.GetString(5),
                InBox = reader.GetInt32(6) == 1,
                BootCritical = reader.GetInt32(7) == 1,
                ClassName = reader.IsDBNull(8) ? null : reader.GetString(8),
                FirstSeenUtc = DateTimeOffset.Parse(reader.GetString(9)),
                LastSeenUtc = DateTimeOffset.Parse(reader.GetString(10))
            });
        }

        return list;
    }

    public PackageRecord? LatestPackage(string publishedInf) =>
        GetPackages()
            .Where(p => string.Equals(p.PublishedInf, publishedInf, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(p => p.Generation)
            .FirstOrDefault();

    public void InsertAction(ActionRecord action)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Action(ActionId, Kind, Target, ApprovedUtc, StartedUtc, FinishedUtc, ExitCode, Status, Reason, PlanJson, Verification, AppliedVersion, ProblemCodeAfter, DeviceCheckNotes)
            VALUES ($id, $kind, $target, $appr, $start, $fin, $exit, $status, $reason, $plan, $ver, $aver, $prob, $notes)
            """;
        BindAction(cmd, action);
        cmd.ExecuteNonQuery();
    }

    public void UpdateAction(ActionRecord action)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = """
            UPDATE Action SET StartedUtc=$start, FinishedUtc=$fin, ExitCode=$exit, Status=$status, Reason=$reason,
              Verification=$ver, AppliedVersion=$aver, ProblemCodeAfter=$prob, DeviceCheckNotes=$notes
            WHERE ActionId=$id
            """;
        BindAction(cmd, action);
        cmd.ExecuteNonQuery();
    }

    public IReadOnlyList<ActionRecord> GetActions()
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT ActionId, Kind, Target, ApprovedUtc, StartedUtc, FinishedUtc, ExitCode, Status, Reason, PlanJson, Verification, AppliedVersion, ProblemCodeAfter, DeviceCheckNotes FROM Action ORDER BY ApprovedUtc DESC";
        using var reader = cmd.ExecuteReader();
        var list = new List<ActionRecord>();
        while (reader.Read())
        {
            list.Add(new ActionRecord
            {
                ActionId = reader.GetString(0),
                Kind = Enum.Parse<ActionKind>(reader.GetString(1)),
                Target = reader.GetString(2),
                ApprovedUtc = DateTimeOffset.Parse(reader.GetString(3)),
                StartedUtc = reader.IsDBNull(4) ? null : DateTimeOffset.Parse(reader.GetString(4)),
                FinishedUtc = reader.IsDBNull(5) ? null : DateTimeOffset.Parse(reader.GetString(5)),
                ExitCode = reader.IsDBNull(6) ? null : reader.GetInt32(6),
                Status = Enum.Parse<ActionStatus>(reader.GetString(7)),
                Reason = reader.IsDBNull(8) ? null : reader.GetString(8),
                PlanJson = reader.IsDBNull(9) ? null : reader.GetString(9),
                Verification = reader.IsDBNull(10) ? null : reader.GetString(10),
                AppliedVersion = reader.IsDBNull(11) ? null : reader.GetString(11),
                ProblemCodeAfter = reader.IsDBNull(12) ? null : (uint)reader.GetInt64(12),
                DeviceCheckNotes = reader.IsDBNull(13) ? null : reader.GetString(13)
            });
        }

        return list;
    }

    public void InsertBackup(BackupRecord backup)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Backup(BackupId, ActionId, PublishedInf, Folder, FileListJson, HashJson, Verified, CreatedUtc)
            VALUES ($id, $action, $inf, $folder, $files, $hash, $ok, $at)
            """;
        cmd.Parameters.AddWithValue("$id", backup.BackupId);
        cmd.Parameters.AddWithValue("$action", (object?)backup.ActionId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$inf", backup.PublishedInf);
        cmd.Parameters.AddWithValue("$folder", backup.Folder);
        cmd.Parameters.AddWithValue("$files", (object?)backup.FileListJson ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$hash", (object?)backup.HashJson ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$ok", backup.Verified ? 1 : 0);
        cmd.Parameters.AddWithValue("$at", backup.CreatedUtc.ToString("o"));
        cmd.ExecuteNonQuery();
    }

    public IReadOnlyList<BackupRecord> GetBackups()
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT BackupId, ActionId, PublishedInf, Folder, FileListJson, HashJson, Verified, CreatedUtc FROM Backup ORDER BY CreatedUtc DESC";
        using var reader = cmd.ExecuteReader();
        var list = new List<BackupRecord>();
        while (reader.Read())
        {
            list.Add(new BackupRecord
            {
                BackupId = reader.GetString(0),
                ActionId = reader.IsDBNull(1) ? null : reader.GetString(1),
                PublishedInf = reader.GetString(2),
                Folder = reader.GetString(3),
                FileListJson = reader.IsDBNull(4) ? null : reader.GetString(4),
                HashJson = reader.IsDBNull(5) ? null : reader.GetString(5),
                Verified = reader.GetInt32(6) == 1,
                CreatedUtc = DateTimeOffset.Parse(reader.GetString(7))
            });
        }

        return list;
    }

    public void PurgeHistory(DateTimeOffset nowUtc)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = """
            DELETE FROM Binding WHERE ScanId IN (SELECT ScanId FROM Scan WHERE FinishedUtc < $scan);
            DELETE FROM Scan WHERE FinishedUtc < $scan;
            DELETE FROM Action WHERE ApprovedUtc < $action;
            """;
        cmd.Parameters.AddWithValue("$scan", nowUtc.Subtract(Retention.ScanHistory).ToString("o"));
        cmd.Parameters.AddWithValue("$action", nowUtc.Subtract(Retention.ActionHistory).ToString("o"));
        cmd.ExecuteNonQuery();
    }

    public void MarkInterruptedActions()
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "UPDATE Action SET Status=$wait, Reason=COALESCE(Reason, '異常終了のため再確認待ち') WHERE Status IN ('Running','Approved')";
        cmd.Parameters.AddWithValue("$wait", ActionStatus.AwaitingRecheck.ToString());
        cmd.ExecuteNonQuery();
    }

    private void Initialize()
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS Device (
              InstanceId TEXT PRIMARY KEY,
              ContainerId TEXT,
              GroupKey TEXT NOT NULL,
              ClassName TEXT,
              ClassGuid TEXT,
              FriendlyName TEXT,
              Description TEXT,
              Manufacturer TEXT,
              HardwareIds TEXT,
              Enumerator TEXT,
              ParentId TEXT,
              ChildIds TEXT,
              Purpose TEXT,
              Disposition INTEGER NOT NULL DEFAULT 0,
              UserProtected INTEGER NOT NULL DEFAULT 0,
              ProtectionReasons TEXT,
              FirstRegisteredUtc TEXT NOT NULL,
              LastSeenPresentUtc TEXT,
              FirstSeenAbsentUtc TEXT,
              EverSeenPresent INTEGER NOT NULL DEFAULT 0,
              LastInf TEXT,
              LastInfUnknown INTEGER NOT NULL DEFAULT 0,
              LastProblemCode INTEGER,
              LastProblemFetchOk INTEGER NOT NULL DEFAULT 0,
              LastPresent INTEGER NOT NULL DEFAULT 0,
              SerialProtected TEXT,
              PossibleRelatedInstanceId TEXT,
              IdentityConfirmed INTEGER NOT NULL DEFAULT 0,
              StillRegistered INTEGER NOT NULL DEFAULT 1
            );
            CREATE TABLE IF NOT EXISTS Tag (
              InstanceId TEXT NOT NULL,
              Tag TEXT NOT NULL,
              PRIMARY KEY (InstanceId, Tag)
            );
            CREATE TABLE IF NOT EXISTS Scan (
              ScanId INTEGER PRIMARY KEY AUTOINCREMENT,
              StartedUtc TEXT NOT NULL,
              FinishedUtc TEXT NOT NULL,
              Success INTEGER NOT NULL,
              Complete INTEGER NOT NULL,
              IncompleteReason TEXT
            );
            CREATE TABLE IF NOT EXISTS Binding (
              ScanId INTEGER NOT NULL,
              InstanceId TEXT NOT NULL,
              Present INTEGER NOT NULL,
              InfName TEXT,
              InfUnknown INTEGER NOT NULL,
              ProblemCode INTEGER,
              ProblemFetchOk INTEGER NOT NULL,
              PRIMARY KEY (ScanId, InstanceId)
            );
            CREATE TABLE IF NOT EXISTS Package (
              PublishedInf TEXT NOT NULL,
              Generation INTEGER NOT NULL,
              OriginalFileName TEXT,
              ProviderName TEXT,
              Version TEXT,
              ContentHash TEXT,
              InBox INTEGER NOT NULL,
              BootCritical INTEGER NOT NULL,
              ClassName TEXT,
              FirstSeenUtc TEXT NOT NULL,
              LastSeenUtc TEXT NOT NULL,
              PRIMARY KEY (PublishedInf, Generation)
            );
            CREATE TABLE IF NOT EXISTS Action (
              ActionId TEXT PRIMARY KEY,
              Kind TEXT NOT NULL,
              Target TEXT NOT NULL,
              ApprovedUtc TEXT NOT NULL,
              StartedUtc TEXT,
              FinishedUtc TEXT,
              ExitCode INTEGER,
              Status TEXT NOT NULL,
              Reason TEXT,
              PlanJson TEXT,
              Verification TEXT,
              AppliedVersion TEXT,
              ProblemCodeAfter INTEGER,
              DeviceCheckNotes TEXT
            );
            CREATE TABLE IF NOT EXISTS Backup (
              BackupId TEXT PRIMARY KEY,
              ActionId TEXT,
              PublishedInf TEXT NOT NULL,
              Folder TEXT NOT NULL,
              FileListJson TEXT,
              HashJson TEXT,
              Verified INTEGER NOT NULL,
              CreatedUtc TEXT NOT NULL
            );
            """;
        cmd.ExecuteNonQuery();
    }

    private static DeviceRecord ReadDevice(SqliteDataReader reader) => new()
    {
        InstanceId = reader.GetString(reader.GetOrdinal("InstanceId")),
        ContainerId = GetString(reader, "ContainerId"),
        GroupKey = reader.GetString(reader.GetOrdinal("GroupKey")),
        ClassName = GetString(reader, "ClassName"),
        ClassGuid = GetString(reader, "ClassGuid"),
        FriendlyName = GetString(reader, "FriendlyName"),
        Description = GetString(reader, "Description"),
        Manufacturer = GetString(reader, "Manufacturer"),
        HardwareIds = GetString(reader, "HardwareIds"),
        Enumerator = GetString(reader, "Enumerator"),
        ParentId = GetString(reader, "ParentId"),
        ChildIds = GetString(reader, "ChildIds"),
        Purpose = GetString(reader, "Purpose"),
        Disposition = (UserDisposition)reader.GetInt32(reader.GetOrdinal("Disposition")),
        UserProtected = reader.GetInt32(reader.GetOrdinal("UserProtected")) == 1,
        ProtectionReasons = GetString(reader, "ProtectionReasons"),
        FirstRegisteredUtc = DateTimeOffset.Parse(reader.GetString(reader.GetOrdinal("FirstRegisteredUtc"))),
        LastSeenPresentUtc = GetDto(reader, "LastSeenPresentUtc"),
        FirstSeenAbsentUtc = GetDto(reader, "FirstSeenAbsentUtc"),
        EverSeenPresent = reader.GetInt32(reader.GetOrdinal("EverSeenPresent")) == 1,
        LastInf = GetString(reader, "LastInf"),
        LastInfUnknown = reader.GetInt32(reader.GetOrdinal("LastInfUnknown")) == 1,
        LastProblemCode = reader.IsDBNull(reader.GetOrdinal("LastProblemCode")) ? null : (uint)reader.GetInt64(reader.GetOrdinal("LastProblemCode")),
        LastProblemFetchOk = reader.GetInt32(reader.GetOrdinal("LastProblemFetchOk")) == 1,
        LastPresent = reader.GetInt32(reader.GetOrdinal("LastPresent")) == 1,
        SerialProtected = GetString(reader, "SerialProtected"),
        PossibleRelatedInstanceId = GetString(reader, "PossibleRelatedInstanceId"),
        IdentityConfirmed = reader.GetInt32(reader.GetOrdinal("IdentityConfirmed")) == 1,
        StillRegistered = reader.GetOrdinal("StillRegistered") >= 0 && reader.GetInt32(reader.GetOrdinal("StillRegistered")) == 1
    };

    private static void BindDevice(SqliteCommand cmd, DeviceRecord d)
    {
        cmd.Parameters.AddWithValue("$InstanceId", d.InstanceId);
        cmd.Parameters.AddWithValue("$ContainerId", (object?)d.ContainerId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$GroupKey", d.GroupKey);
        cmd.Parameters.AddWithValue("$ClassName", (object?)d.ClassName ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$ClassGuid", (object?)d.ClassGuid ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$FriendlyName", (object?)d.FriendlyName ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$Description", (object?)d.Description ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$Manufacturer", (object?)d.Manufacturer ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$HardwareIds", (object?)d.HardwareIds ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$Enumerator", (object?)d.Enumerator ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$ParentId", (object?)d.ParentId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$ChildIds", (object?)d.ChildIds ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$Purpose", (object?)d.Purpose ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$Disposition", (int)d.Disposition);
        cmd.Parameters.AddWithValue("$UserProtected", d.UserProtected ? 1 : 0);
        cmd.Parameters.AddWithValue("$ProtectionReasons", (object?)d.ProtectionReasons ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$FirstRegisteredUtc", d.FirstRegisteredUtc.ToString("o"));
        cmd.Parameters.AddWithValue("$LastSeenPresentUtc", (object?)d.LastSeenPresentUtc?.ToString("o") ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$FirstSeenAbsentUtc", (object?)d.FirstSeenAbsentUtc?.ToString("o") ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$EverSeenPresent", d.EverSeenPresent ? 1 : 0);
        cmd.Parameters.AddWithValue("$LastInf", (object?)d.LastInf ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$LastInfUnknown", d.LastInfUnknown ? 1 : 0);
        cmd.Parameters.AddWithValue("$LastProblemCode", (object?)d.LastProblemCode ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$LastProblemFetchOk", d.LastProblemFetchOk ? 1 : 0);
        cmd.Parameters.AddWithValue("$LastPresent", d.LastPresent ? 1 : 0);
        cmd.Parameters.AddWithValue("$SerialProtected", (object?)d.SerialProtected ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$PossibleRelatedInstanceId", (object?)d.PossibleRelatedInstanceId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$IdentityConfirmed", d.IdentityConfirmed ? 1 : 0);
        cmd.Parameters.AddWithValue("$StillRegistered", d.StillRegistered ? 1 : 0);
    }

    private static void BindAction(SqliteCommand cmd, ActionRecord action)
    {
        cmd.Parameters.AddWithValue("$id", action.ActionId);
        cmd.Parameters.AddWithValue("$kind", action.Kind.ToString());
        cmd.Parameters.AddWithValue("$target", action.Target);
        cmd.Parameters.AddWithValue("$appr", action.ApprovedUtc.ToString("o"));
        cmd.Parameters.AddWithValue("$start", (object?)action.StartedUtc?.ToString("o") ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$fin", (object?)action.FinishedUtc?.ToString("o") ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$exit", (object?)action.ExitCode ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$status", action.Status.ToString());
        cmd.Parameters.AddWithValue("$reason", (object?)action.Reason ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$plan", (object?)action.PlanJson ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$ver", (object?)action.Verification ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$aver", (object?)action.AppliedVersion ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$prob", (object?)action.ProblemCodeAfter ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$notes", (object?)action.DeviceCheckNotes ?? DBNull.Value);
    }

    private static string? GetString(SqliteDataReader reader, string name)
    {
        var i = reader.GetOrdinal(name);
        return reader.IsDBNull(i) ? null : reader.GetString(i);
    }

    private static DateTimeOffset? GetDto(SqliteDataReader reader, string name)
    {
        var i = reader.GetOrdinal(name);
        return reader.IsDBNull(i) ? null : DateTimeOffset.Parse(reader.GetString(i));
    }
}

public sealed class SharedProtectionStore
{
    private readonly string _path;

    public SharedProtectionStore(string databasePath)
    {
        _path = databasePath;
    }

    public bool TryRead(out IReadOnlyList<SharedProtectionEntry> entries, out string? error)
    {
        entries = [];
        error = null;
        if (!File.Exists(_path))
        {
            entries = [];
            return true;
        }

        try
        {
            using var store = new SharedDb(_path);
            entries = store.Read();
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public void Write(IEnumerable<SharedProtectionEntry> entries)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        using var store = new SharedDb(_path);
        store.Replace(entries);
    }

    public ReleasePolicy ReadPolicy()
    {
        if (!File.Exists(_path))
        {
            return new ReleasePolicy();
        }

        try
        {
            using var store = new SharedDb(_path);
            return store.ReadPolicy();
        }
        catch
        {
            return new ReleasePolicy { ParserUntrusted = true };
        }
    }

    public void WritePolicy(ReleasePolicy policy)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        using var store = new SharedDb(_path);
        store.WritePolicy(policy);
    }

    private sealed class SharedDb : IDisposable
    {
        private readonly SqliteConnection _connection;

        public SharedDb(string path)
        {
            _connection = new SqliteConnection($"Data Source={path}");
            _connection.Open();
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE IF NOT EXISTS SharedProtection (
                  InstanceId TEXT PRIMARY KEY,
                  Reason TEXT NOT NULL
                );
                CREATE TABLE IF NOT EXISTS ReleasePolicy (
                  Id INTEGER PRIMARY KEY CHECK (Id = 1),
                  ParserUntrusted INTEGER NOT NULL,
                  EnabledClasses TEXT NOT NULL
                );
                INSERT OR IGNORE INTO ReleasePolicy(Id, ParserUntrusted, EnabledClasses) VALUES (1, 0, '');
                """;
            cmd.ExecuteNonQuery();
        }

        public IReadOnlyList<SharedProtectionEntry> Read()
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = "SELECT InstanceId, Reason FROM SharedProtection";
            using var reader = cmd.ExecuteReader();
            var list = new List<SharedProtectionEntry>();
            while (reader.Read())
            {
                list.Add(new SharedProtectionEntry { InstanceId = reader.GetString(0), Reason = reader.GetString(1) });
            }

            return list;
        }

        public void Replace(IEnumerable<SharedProtectionEntry> entries)
        {
            using var tx = _connection.BeginTransaction();
            using (var clear = _connection.CreateCommand())
            {
                clear.Transaction = tx;
                clear.CommandText = "DELETE FROM SharedProtection";
                clear.ExecuteNonQuery();
            }

            foreach (var entry in entries)
            {
                using var cmd = _connection.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = "INSERT INTO SharedProtection(InstanceId, Reason) VALUES ($id, $r)";
                cmd.Parameters.AddWithValue("$id", entry.InstanceId);
                cmd.Parameters.AddWithValue("$r", entry.Reason);
                cmd.ExecuteNonQuery();
            }

            tx.Commit();
        }

        public ReleasePolicy ReadPolicy()
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = "SELECT ParserUntrusted, EnabledClasses FROM ReleasePolicy WHERE Id=1";
            using var reader = cmd.ExecuteReader();
            if (!reader.Read())
            {
                return new ReleasePolicy();
            }

            var classes = reader.GetString(1)
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            return new ReleasePolicy
            {
                ParserUntrusted = reader.GetInt32(0) == 1,
                EnabledClasses = new HashSet<string>(classes, StringComparer.OrdinalIgnoreCase)
            };
        }

        public void WritePolicy(ReleasePolicy policy)
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = "UPDATE ReleasePolicy SET ParserUntrusted=$p, EnabledClasses=$c WHERE Id=1";
            cmd.Parameters.AddWithValue("$p", policy.ParserUntrusted ? 1 : 0);
            cmd.Parameters.AddWithValue("$c", string.Join(',', policy.EnabledClasses));
            cmd.ExecuteNonQuery();
        }

        public void Dispose() => _connection.Dispose();
    }
}
