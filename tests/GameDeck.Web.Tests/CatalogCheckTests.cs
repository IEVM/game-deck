using GameDeck.Simulation.Catalog;
using GameDeck.Web.Catalog;

namespace GameDeck.Web.Tests;

public sealed class CatalogCheckTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("gamedeck-catalog-check-tests-");
    private readonly StringWriter _output = new();
    private readonly StringWriter _error = new();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _folder.Delete(recursive: true);
        _output.Dispose();
        _error.Dispose();
    }

    [Fact]
    public async Task Names_the_games_of_a_folder_it_reads_whole()
    {
        await WriteSamplesAsync();

        (await CheckAsync(_folder.FullName)).ShouldBe(0);

        _output.ToString().ShouldBe("""
            GameDeck reads all 2 manifests:
              Enshrouded (enshrouded)
              Minecraft (minecraft)

            """.ReplaceLineEndings());
        _error.ToString().ShouldBeEmpty();
    }

    [Fact]
    public async Task Says_which_manifests_it_would_leave_out_and_why()
    {
        await WriteSamplesAsync();
        await File.WriteAllTextAsync(Path.Combine(_folder.FullName, "valheim.yaml"), "schema: 1\nid: valheim\n", Cancellation);

        (await CheckAsync(_folder.FullName)).ShouldBe(1);

        _error.ToString().ShouldBe("""
            valheim.yaml: name is missing. world is missing.
            GameDeck leaves out 1 manifest of 3 manifests.

            """.ReplaceLineEndings());
        _output.ToString().ShouldBeEmpty();
    }

    [Fact]
    public async Task A_folder_without_manifests_is_not_a_catalog()
    {
        await File.WriteAllTextAsync(Path.Combine(_folder.FullName, "README.md"), "# Games\n", Cancellation);

        (await CheckAsync(_folder.FullName)).ShouldBe(1);

        _error.ToString().ShouldContain($"There are no manifests, .yaml or .yml files, in {_folder.FullName}.");
    }

    [Fact]
    public async Task A_folder_that_is_not_there_is_not_a_catalog()
    {
        var missing = Path.Combine(_folder.FullName, "missing");

        (await CheckAsync(missing)).ShouldBe(1);

        _error.ToString().ShouldContain($"There is no folder {missing}.");
    }

    [Theory]
    [InlineData]
    [InlineData("one", "two")]
    public async Task Takes_exactly_one_folder(params string[] folders)
    {
        (await CatalogCheck.RunAsync([CatalogCheck.Argument, .. folders], _output, _error)).ShouldBe(2);

        _error.ToString().ShouldStartWith("usage: dotnet GameDeck.Web.dll --check-catalog <folder>");
    }

    private Task<int> CheckAsync(string folder) =>
        CatalogCheck.RunAsync([CatalogCheck.Argument, folder], _output, _error);

    private async Task WriteSamplesAsync()
    {
        foreach (var file in SimulatedCatalogSource.Samples())
        {
            await File.WriteAllTextAsync(Path.Combine(_folder.FullName, file.Name), file.Text, Cancellation);
        }
    }
}
