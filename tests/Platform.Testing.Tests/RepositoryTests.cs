namespace Platform.Testing.Tests;

public sealed class RepositoryTests
{
    private static readonly string _root = FindRoot();
    private static readonly string[] _productionFolders = ["src", "samples"];

    [Fact]
    public void Image_Matches_DockerCompose()
    {
        var compose = File.ReadLines(Path.Combine(_root, "deploy", "docker-compose.yml"));

        Assert.Contains($"image: {PostgresFixture.Image}", compose.Select(line => line.Trim()));
    }

    [Fact]
    public void KeycloakImage_Matches_DockerCompose()
    {
        var compose = File.ReadLines(Path.Combine(_root, "deploy", "docker-compose.yml"));

        Assert.Contains($"image: {KeycloakFixture.Image}", compose.Select(line => line.Trim()));
    }

    [Fact]
    public void MailpitImage_Matches_DockerCompose()
    {
        var compose = File.ReadLines(Path.Combine(_root, "deploy", "docker-compose.yml"));

        Assert.Contains($"image: {KeycloakFixture.MailpitImage}", compose.Select(line => line.Trim()));
    }

    [Fact]
    public void ProductionProjects_DoNotReference_PlatformTesting()
    {
        var projects = _productionFolders
            .Select(folder => Path.Combine(_root, folder))
            .Where(Directory.Exists)
            .SelectMany(folder => Directory.EnumerateFiles(folder, "*.csproj", SearchOption.AllDirectories))
            .Where(path => Path.GetFileName(path) != "Platform.Testing.csproj")
            .ToList();

        Assert.NotEmpty(projects);
        Assert.DoesNotContain(
            projects,
            path => File.ReadAllText(path).Contains("Platform.Testing", StringComparison.Ordinal));
    }

    private static string FindRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Platform.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Platform.slnx not found.");
    }
}
