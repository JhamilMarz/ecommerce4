using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Platform.MultiTenancy.Tests;

/// <summary>
/// Product-like tenant DbContext with two migrations and no default schema. Every migration records itself in
/// <c>applied_migrations</c>, so tests can count how often each one ran.
/// </summary>
internal sealed class NotesDbContext(DbContextOptions<NotesDbContext> options) : DbContext(options)
{
    public const string CreateNotesId = "20261221000001_CreateNotes";
    public const string AddTagsId = "20261221000002_AddTags";

    /// <summary>A table with this name in the tenant schema makes <see cref="AddTags"/> fail after its DDL.</summary>
    public const string FailMarkerTable = "fail_next_migration";

    public DbSet<Note> Notes => Set<Note>();

    public DbSet<Tag> Tags => Set<Tag>();

    // Hand-written test migrations have no model snapshot; real products generate both with dotnet ef.
    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder) =>
        optionsBuilder.ConfigureWarnings(warnings => warnings.Ignore(RelationalEventId.PendingModelChangesWarning));

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Note>(note =>
        {
            note.ToTable("notes");
            note.Property(n => n.Id).HasColumnName("id").ValueGeneratedNever();
            note.Property(n => n.Text).HasColumnName("text");
        });
        modelBuilder.Entity<Tag>(tag =>
        {
            tag.ToTable("tags");
            tag.Property(t => t.Id).HasColumnName("id").ValueGeneratedNever();
            tag.Property(t => t.Name).HasColumnName("name");
        });
    }
}

internal sealed class Note
{
    public int Id { get; set; }

    public required string Text { get; set; }
}

internal sealed class Tag
{
    public int Id { get; set; }

    public required string Name { get; set; }
}

[DbContext(typeof(NotesDbContext))]
[Migration(NotesDbContext.CreateNotesId)]
internal sealed class CreateNotes : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "applied_migrations",
            columns: table => new { id = table.Column<string>(type: "text", nullable: false) });
        migrationBuilder.CreateTable(
            name: "notes",
            columns: table => new
            {
                id = table.Column<int>(type: "integer", nullable: false),
                text = table.Column<string>(type: "text", nullable: false),
            },
            constraints: table => table.PrimaryKey("pk_notes", x => x.id));
        migrationBuilder.Sql("INSERT INTO applied_migrations (id) VALUES ('CreateNotes');");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "notes");
        migrationBuilder.DropTable(name: "applied_migrations");
    }
}

[DbContext(typeof(NotesDbContext))]
[Migration(NotesDbContext.AddTagsId)]
internal sealed class AddTags : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "tags",
            columns: table => new
            {
                id = table.Column<int>(type: "integer", nullable: false),
                name = table.Column<string>(type: "text", nullable: false),
            },
            constraints: table => table.PrimaryKey("pk_tags", x => x.id));
        migrationBuilder.Sql($"""
            DO $$
            BEGIN
                IF EXISTS (SELECT 1 FROM pg_tables
                           WHERE schemaname = current_schema() AND tablename = '{NotesDbContext.FailMarkerTable}') THEN
                    RAISE EXCEPTION 'forced migration failure';
                END IF;
            END $$;
            """);
        migrationBuilder.Sql("INSERT INTO applied_migrations (id) VALUES ('AddTags');");
    }

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.DropTable(name: "tags");
}
