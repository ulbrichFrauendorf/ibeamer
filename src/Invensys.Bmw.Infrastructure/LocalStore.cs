using System.Text.Json;
using Invensys.Bmw.Application;
using Invensys.Bmw.Contracts;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Invensys.Bmw.Infrastructure;

public sealed class LocalStore : ILocalStore
{
    private readonly DbContextOptions<HistoryDatabase> history;
    private readonly DbContextOptions<ReferenceDatabase> reference;

    public LocalStore(string directory)
    {
        Location = Path.GetFullPath(directory);
        Directory.CreateDirectory(Location);
        history = new DbContextOptionsBuilder<HistoryDatabase>().UseSqlite(ConnectionString("history.sqlite")).Options;
        reference = new DbContextOptionsBuilder<ReferenceDatabase>().UseSqlite(ConnectionString("reference.sqlite")).Options;
    }

    public string Location { get; }

    public async Task InitializeAsync(CancellationToken ct)
    {
        await using var scans = new HistoryDatabase(history);
        await scans.Database.MigrateAsync(ct);
        await using var definitions = new ReferenceDatabase(reference);
        await definitions.Database.MigrateAsync(ct);
    }

    public async Task<Settings> GetSettingsAsync(CancellationToken ct)
    {
        await using var database = new HistoryDatabase(history);
        var entry = await database.Settings.FindAsync([1], ct);
        return entry is null ? new Settings() : Deserialize<Settings>(entry.Json);
    }

    public async Task<Settings> SaveSettingsAsync(Settings settings, CancellationToken ct)
    {
        if (settings.P2Milliseconds is < 50 or > 5000 || settings.P2ExtendedMilliseconds is < 100 or > 30000 ||
            settings.P2ExtendedMilliseconds < settings.P2Milliseconds || settings.UiScalePercent is < 80 or > 160 ||
            settings.DefaultAdapterId is { Length: > 256 })
            throw new OperationRejectedException("Enter valid diagnostic timeouts and a UI scale between 80% and 160%.");
        await using var database = new HistoryDatabase(history);
        var entry = await database.Settings.FindAsync([1], ct);
        var json = Serialize(settings);
        if (entry is null)
            database.Settings.Add(new SettingRow { Id = 1, Json = json });
        else
            entry.Json = json;
        await database.SaveChangesAsync(ct);
        return settings;
    }

    public async Task AddAsync(StoredRecord record, CancellationToken ct)
    {
        await using var database = new HistoryDatabase(history);
        database.History.Add(ToHistoryRow(record));
        try { await database.SaveChangesAsync(ct); }
        catch (DbUpdateException error) when (record.Kind == "clear" &&
            error.InnerException is SqliteException { SqliteExtendedErrorCode: 787 })
        {
            throw new OperationRejectedException("A required fault-clear snapshot is missing. Review a new preview.");
        }
    }

    private static HistoryRow ToHistoryRow(StoredRecord record) => new()
    {
        Id = record.Id, Kind = record.Kind, UtcTicks = record.Timestamp.UtcTicks,
        Vin = record.Vehicle.Vin, Mode = record.Vehicle.Mode, Complete = record.Complete,
        FaultCount = record.FaultCount, Json = Serialize(record)
    };

    public async Task UpdateAuditAsync(StoredRecord record, CancellationToken ct, StoredRecord? verification = null)
    {
        if (record.Kind != "clear")
            throw new ArgumentException("Only fault clear audits can be updated.", nameof(record));
        await using var database = new HistoryDatabase(history);
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        if (verification is not null)
        {
            database.History.Add(ToHistoryRow(verification));
            await database.SaveChangesAsync(ct);
        }
        var entry = await database.History.FindAsync([record.Id], ct);
        if (entry is null || entry.Kind != "clear")
            throw new InvalidOperationException("Clear audit was not initialized.");
        entry.Complete = record.Complete;
        entry.Json = Serialize(record);
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task<StoredRecord?> FindAsync(Guid id, CancellationToken ct)
    {
        await using var database = new HistoryDatabase(history);
        var entry = await database.History.FindAsync([id], ct);
        return entry is null ? null : Deserialize<StoredRecord>(entry.Json);
    }

    public async Task<HistoryPage> ListAsync(HistoryPageRequest request, CancellationToken ct)
    {
        await using var database = new HistoryDatabase(history);
        var query = database.History.AsNoTracking();
        if (request.Kind is { } kind)
            query = query.Where(row => row.Kind == kind);
        if (request.After is { } cursor)
            query = query.Where(row => row.UtcTicks < cursor.Timestamp.UtcTicks ||
                (row.UtcTicks == cursor.Timestamp.UtcTicks && row.Id.CompareTo(cursor.Id) > 0));
        const int pageSize = 25;
        var rows = await query.OrderByDescending(row => row.UtcTicks).ThenBy(row => row.Id).Take(pageSize + 1)
            .Select(row => new { row.Id, row.Kind, row.UtcTicks, row.Vin, row.Mode, row.Complete, row.FaultCount,
                ScanJson = row.Kind == "scan" ? row.Json : null }).ToArrayAsync(ct);
        var items = rows.Take(pageSize).Select(row =>
        {
            var scan = row.ScanJson is null ? null : Deserialize<StoredRecord>(row.ScanJson).Data.Deserialize<Scan>(WireJson.Options);
            return new HistorySummary(row.Id, row.Kind, new DateTimeOffset(row.UtcTicks, TimeSpan.Zero), row.Vin, row.Mode,
                row.Complete && (scan is null || scan.Purpose == ScanPurpose.FullVehicle), row.FaultCount, scan?.Purpose,
                scan?.RequestedAddresses is { } addresses ? string.Join(",", addresses) : null, scan?.ScopeComplete ?? false);
        }).ToArray();
        return new(items, rows.Length > pageSize ? new HistoryCursor(items[^1].Timestamp, items[^1].Id) : null);
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken ct)
    {
        await using var database = new HistoryDatabase(history);
        try { return await database.History.Where(entry => entry.Id == id).ExecuteDeleteAsync(ct) > 0; }
        catch (SqliteException error) when (error.SqliteExtendedErrorCode == 1811 &&
            error.Message.Contains("Fault-clear evidence is retained", StringComparison.Ordinal))
        {
            throw new OperationRejectedException("Clear audits and the snapshots they reference are retained.");
        }
    }

    public async Task<CataloguePage> ListDefinitionsAsync(CataloguePageRequest request, CancellationToken ct)
    {
        await using var database = new ReferenceDatabase(reference);
        var query = database.Definitions.AsNoTracking();
        if (request.After is { } key)
            query = query.Where(row => row.Cafd.CompareTo(key.Cafd) > 0 || (row.Cafd == key.Cafd &&
                (row.Version.CompareTo(key.Version) > 0 || (row.Version == key.Version &&
                    (row.Variant.CompareTo(key.Variant) > 0 || (row.Variant == key.Variant && row.Mode > key.Mode))))));
        const int pageSize = 25;
        var rows = await query.OrderBy(row => row.Cafd).ThenBy(row => row.Version).ThenBy(row => row.Variant).ThenBy(row => row.Mode)
            .Take(pageSize + 1).Select(row => row.Json).ToArrayAsync(ct);
        var items = rows.Take(pageSize).Select(Deserialize<CodingDefinition>).Select(row =>
            new DefinitionSummary(row.Cafd, row.Version, row.Variant, row.Mode, row.Source, row.Parameters.Length)).ToArray();
        var last = items.LastOrDefault();
        return new(items, rows.Length > pageSize && last is not null ? new(last.Cafd, last.Version, last.Variant, last.Mode) : null);
    }

    public async Task<CodingDefinition?> FindDefinitionAsync(string cafd, string version, string variant, VehicleMode mode, CancellationToken ct)
    {
        await using var database = new ReferenceDatabase(reference);
        var row = await database.Definitions.FindAsync([cafd, version, variant, mode], ct);
        return row is null ? null : Deserialize<CodingDefinition>(row.Json);
    }

    public async Task ImportDefinitionAsync(CodingDefinition definition, CancellationToken ct)
    {
        await using var database = new ReferenceDatabase(reference);
        var row = await database.Definitions.FindAsync([definition.Cafd, definition.Version, definition.Variant, definition.Mode], ct);
        var json = Serialize(definition);
        if (row is not null)
        {
            if (row.Json != json)
                throw new OperationRejectedException("A different definition already occupies this exact CAFD, version and variant.");
            return;
        }
        database.Definitions.Add(new DefinitionRow
        {
            Cafd = definition.Cafd, Version = definition.Version, Variant = definition.Variant, Mode = definition.Mode,
            ImportedUtcTicks = DateTimeOffset.UtcNow.UtcTicks, Json = json
        });
        await database.SaveChangesAsync(ct);
    }

    private string ConnectionString(string filename) => new SqliteConnectionStringBuilder
    {
        DataSource = Path.Combine(Location, filename),
        ForeignKeys = true
    }.ToString();

    private static string Serialize<T>(T value) => JsonSerializer.Serialize(value, WireJson.Options);
    private static T Deserialize<T>(string value) => JsonSerializer.Deserialize<T>(value, WireJson.Options)
        ?? throw new InvalidDataException("Invalid stored record.");
}

internal sealed class HistoryRow
{
    public Guid Id { get; set; }
    public required string Kind { get; set; }
    public long UtcTicks { get; set; }
    public required string Vin { get; set; }
    public VehicleMode Mode { get; set; }
    public bool Complete { get; set; }
    public int? FaultCount { get; set; }
    public required string Json { get; set; }
}

internal sealed class SettingRow
{
    public int Id { get; set; }
    public required string Json { get; set; }
}

internal sealed class DefinitionRow
{
    public required string Cafd { get; set; }
    public required string Version { get; set; }
    public required string Variant { get; set; }
    public VehicleMode Mode { get; set; }
    public long ImportedUtcTicks { get; set; }
    public required string Json { get; set; }
}

internal sealed class HistoryDatabase(DbContextOptions<HistoryDatabase> options) : DbContext(options)
{
    public DbSet<HistoryRow> History => Set<HistoryRow>();
    public DbSet<SettingRow> Settings => Set<SettingRow>();
    protected override void OnModelCreating(ModelBuilder modelBuilder) => Configure(modelBuilder);

    internal static void Configure(ModelBuilder model)
    {
        model.Entity<HistoryRow>(entry =>
        {
            entry.ToTable("History").HasKey(row => row.Id);
            entry.Property(row => row.Id).ValueGeneratedNever();
            entry.HasIndex(row => row.UtcTicks);
        });
        model.Entity<SettingRow>(entry =>
        {
            entry.ToTable("Settings").HasKey(row => row.Id);
            entry.Property(row => row.Id).ValueGeneratedNever();
        });
    }
}

internal sealed class ReferenceDatabase(DbContextOptions<ReferenceDatabase> options) : DbContext(options)
{
    public DbSet<DefinitionRow> Definitions => Set<DefinitionRow>();
    protected override void OnModelCreating(ModelBuilder modelBuilder) => Configure(modelBuilder);

    internal static void Configure(ModelBuilder model) => model.Entity<DefinitionRow>().ToTable("Definitions")
        .HasKey(row => new { row.Cafd, row.Version, row.Variant, row.Mode });
}
