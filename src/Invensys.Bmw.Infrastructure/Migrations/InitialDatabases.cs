using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Invensys.Bmw.Infrastructure.Migrations;

[DbContext(typeof(HistoryDatabase))]
[Migration("20261206000000_InitialHistory")]
public sealed class InitialHistory : Migration
{
    protected override void Up(MigrationBuilder migration)
    {
        migration.CreateTable("History",
            columns: table => new
            {
                Id = table.Column<Guid>("TEXT", nullable: false),
                Kind = table.Column<string>("TEXT", nullable: false),
                UtcTicks = table.Column<long>("INTEGER", nullable: false),
                Vin = table.Column<string>("TEXT", nullable: false),
                Mode = table.Column<int>("INTEGER", nullable: false),
                Complete = table.Column<bool>("INTEGER", nullable: false),
                FaultCount = table.Column<int>("INTEGER", nullable: true),
                Json = table.Column<string>("TEXT", nullable: false)
            },
            constraints: table => table.PrimaryKey("PK_History", row => row.Id));
        migration.CreateIndex("IX_History_UtcTicks", "History", "UtcTicks");
        migration.CreateTable("Settings",
            columns: table => new
            {
                Id = table.Column<int>("INTEGER", nullable: false),
                Json = table.Column<string>("TEXT", nullable: false)
            },
            constraints: table => table.PrimaryKey("PK_Settings", row => row.Id));
    }

    protected override void Down(MigrationBuilder migration)
    {
        migration.DropTable("History");
        migration.DropTable("Settings");
    }

    protected override void BuildTargetModel(ModelBuilder modelBuilder) => HistoryDatabase.Configure(modelBuilder);
}

[DbContext(typeof(ReferenceDatabase))]
[Migration("20261206000100_InitialReference")]
public sealed class InitialReference : Migration
{
    protected override void Up(MigrationBuilder migration) =>
        migration.CreateTable("Definitions",
            columns: table => new
            {
                Cafd = table.Column<string>("TEXT", nullable: false),
                Version = table.Column<string>("TEXT", nullable: false),
                Variant = table.Column<string>("TEXT", nullable: false),
                Mode = table.Column<int>("INTEGER", nullable: false),
                ImportedUtcTicks = table.Column<long>("INTEGER", nullable: false),
                Json = table.Column<string>("TEXT", nullable: false)
            },
            constraints: table => table.PrimaryKey("PK_Definitions", row => new { row.Cafd, row.Version, row.Variant, row.Mode }));

    protected override void Down(MigrationBuilder migration) => migration.DropTable("Definitions");
    protected override void BuildTargetModel(ModelBuilder modelBuilder) => ReferenceDatabase.Configure(modelBuilder);
}

[DbContext(typeof(HistoryDatabase))]
public sealed class HistoryModelSnapshot : ModelSnapshot
{
    protected override void BuildModel(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity("Invensys.Bmw.Infrastructure.HistoryRow", row =>
        {
            row.Property<Guid>("Id").HasColumnType("TEXT");
            row.Property<bool>("Complete").HasColumnType("INTEGER");
            row.Property<int?>("FaultCount").HasColumnType("INTEGER");
            row.Property<string>("Json").IsRequired().HasColumnType("TEXT");
            row.Property<string>("Kind").IsRequired().HasColumnType("TEXT");
            row.Property<int>("Mode").HasColumnType("INTEGER");
            row.Property<long>("UtcTicks").HasColumnType("INTEGER");
            row.Property<string>("Vin").IsRequired().HasColumnType("TEXT");
            row.HasKey("Id");
            row.HasIndex("UtcTicks");
            row.ToTable("History");
        });
        modelBuilder.Entity("Invensys.Bmw.Infrastructure.SettingRow", row =>
        {
            row.Property<int>("Id").HasColumnType("INTEGER");
            row.Property<string>("Json").IsRequired().HasColumnType("TEXT");
            row.HasKey("Id");
            row.ToTable("Settings");
        });
    }
}

[DbContext(typeof(ReferenceDatabase))]
public sealed class ReferenceModelSnapshot : ModelSnapshot
{
    protected override void BuildModel(ModelBuilder modelBuilder) =>
        modelBuilder.Entity("Invensys.Bmw.Infrastructure.DefinitionRow", row =>
        {
            row.Property<string>("Cafd").HasColumnType("TEXT");
            row.Property<string>("Version").HasColumnType("TEXT");
            row.Property<string>("Variant").HasColumnType("TEXT");
            row.Property<int>("Mode").HasColumnType("INTEGER");
            row.Property<long>("ImportedUtcTicks").HasColumnType("INTEGER");
            row.Property<string>("Json").IsRequired().HasColumnType("TEXT");
            row.HasKey("Cafd", "Version", "Variant", "Mode");
            row.ToTable("Definitions");
        });
}
