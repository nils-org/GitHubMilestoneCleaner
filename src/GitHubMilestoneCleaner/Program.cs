using GitHubMilestoneCleaner.Commands;
using GitHubMilestoneCleaner.Engines;
using Spectre.Console;
using Spectre.Console.Cli;

var app = new CommandApp();
app.Configure(c =>
{
    c.SetExceptionHandler((ex, _) =>
        {
            if (ex is GitHubAdapter.ExecutionAbortedException aborted)
            {
                // the reason was already reported.
                return aborted.Reason;
            }

            try
            {
                AnsiConsole.WriteException(ex, ExceptionFormats.ShortenEverything);
            }
            catch
            {
                // the formatter of Spectre.Console might fail on some stack traces.
                System.Console.Error.WriteLine(ex.ToString());
            }

            return -99;
        });
    c.AddCommand<CleanVersionBumpsCommand>("version-bumps")
        .WithAlias("versionbumps")
        .WithDescription(
            "Cleans multiple version bumps per library, as they are created by dependabot or renovate.");
    c.AddCommand<MoveContentsCommand>("move")
        .WithDescription("Moves all issues/PRs between milestones.");
#if DEBUG
    c.ValidateExamples();
#endif
});
return app.Run(args);