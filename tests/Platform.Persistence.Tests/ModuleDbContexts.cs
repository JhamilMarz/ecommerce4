using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Platform.Persistence.Tests;

/// <summary>Module-like DbContext in schema <c>alpha</c> with two migrations; the second can be made to fail.</summary>
internal sealed class AlphaDbContext(DbContextOptions<AlphaDbContext> options) : DbContext(options)
{
    public const string Schema = "alpha";
    public const string CreateItemsId = "20261222000001_CreateItems";
    public const string AddLabelsId = "20261222000002_AddLabels";

    /// <summary>A table with this name in schema <c>alpha</c> makes <see cref="AddLabels"/> fail after its DDL.</summary>
    /// <remarks>The comment of the table is the SQLSTATE of the failure.</remarks>
    public const string FailMarkerTable = "fail_next_migration";

    /// <summary>A table with this name in schema <c>alpha</c> makes <see cref="AddLabels"/> take two seconds.</summary>
    public const string SlowMarkerTable = "slow_next_migration";

    public DbSet<Item> Items => Set<Item>();

    // Hand-written test migrations have no model snapshot; real modules generate both with dotnet ef.
    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder) =>
        optionsBuilder.ConfigureWarnings(warnings => warnings.Ignore(RelationalEventId.PendingModelChangesWarning));

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.Entity<Item>(item =>
        {
            item.ToTable("items");
            item.Property(i => i.Id).HasColumnName("id").ValueGeneratedNever();
            item.Property(i => i.Name).HasColumnName("name");
        });
    }
}

/// <summary>Second module DbContext in schema <c>beta</c>, in the same database as <see cref="AlphaDbContext"/>.</summary>
internal sealed class BetaDbContext(DbContextOptions<BetaDbContext> options) : DbContext(options)
{
    public const string Schema = "beta";
    public const string CreateEntriesId = "20261222000001_CreateEntries";

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder) =>
        optionsBuilder.ConfigureWarnings(warnings => warnings.Ignore(RelationalEventId.PendingModelChangesWarning));

    protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.HasDefaultSchema(Schema);
}

internal sealed class AlphaDbContextFactory() : ModuleDbContextFactory<AlphaDbContext>(AlphaDbContext.Schema);

internal sealed class Item
{
    public int Id { get; set; }

    public required string Name { get; set; }
}

[DbContext(typeof(AlphaDbContext))]
[Migration(AlphaDbContext.CreateItemsId)]
internal sealed class CreateItems : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.CreateTable(
            name: "items",
            schema: AlphaDbContext.Schema,
            columns: table => new
            {
                id = table.Column<int>(type: "integer", nullable: false),
                name = table.Column<string>(type: "text", nullable: false),
            },
            constraints: table => table.PrimaryKey("pk_items", x => x.id));

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropTable(name: "items", schema: AlphaDbContext.Schema);
}

[DbContext(typeof(AlphaDbContext))]
[Migration(AlphaDbContext.AddLabelsId)]
internal sealed class AddLabels : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "labels",
            schema: AlphaDbContext.Schema,
            columns: table => new { id = table.Column<int>(type: "integer", nullable: false) },
            constraints: table => table.PrimaryKey("pk_labels", x => x.id));
        migrationBuilder.Sql($"""
            DO $$
            BEGIN
                IF to_regclass('{AlphaDbContext.Schema}.{AlphaDbContext.FailMarkerTable}') IS NOT NULL THEN
                    RAISE EXCEPTION 'forced migration failure' USING ERRCODE =
                        obj_description(to_regclass('{AlphaDbContext.Schema}.{AlphaDbContext.FailMarkerTable}'), 'pg_class');
                END IF;
                IF to_regclass('{AlphaDbContext.Schema}.{AlphaDbContext.SlowMarkerTable}') IS NOT NULL THEN
                    PERFORM pg_sleep(2);
                END IF;
            END $$;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropTable(name: "labels", schema: AlphaDbContext.Schema);
}

[DbContext(typeof(BetaDbContext))]
[Migration(BetaDbContext.CreateEntriesId)]
internal sealed class CreateEntries : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.CreateTable(
            name: "entries",
            schema: BetaDbContext.Schema,
            columns: table => new { id = table.Column<int>(type: "integer", nullable: false) },
            constraints: table => table.PrimaryKey("pk_entries", x => x.id));

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropTable(name: "entries", schema: BetaDbContext.Schema);
}
