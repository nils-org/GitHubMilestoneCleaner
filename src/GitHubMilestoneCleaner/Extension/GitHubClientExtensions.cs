using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using GitHubMilestoneCleaner.Engines;
using Octokit;
using Polly;
using Polly.Retry;
using Spectre.Console;

namespace GitHubMilestoneCleaner.Extension;

public static class GitHubClientExtensions
{
    private const string CancellationTokenSourceKey = "cancellationToken"; 
    private static readonly AsyncRetryPolicy Retry = 
        Policy
            .Handle<ApiException>()
            .Or<HttpRequestException>() // e.g. stale keep-alive connections
            .WaitAndRetryAsync(
                10,
                (_, exception, _) =>
                {
                    var secondsToWait = exception switch
                    {
                        AbuseException ex1 =>
                            ex1.RetryAfterSeconds.HasValue
                                ? ex1.RetryAfterSeconds.Value * 1.5
                                : 30,
                        RateLimitExceededException ex2 => 
                            (ex2.Reset - DateTimeOffset.Now).TotalSeconds * 1.5,
                        HttpRequestException => 2,
                        _ => 30,
                    };

                    return TimeSpan.FromSeconds(secondsToWait);
                },
                (ex, wait, retryCount, ctx) =>
                {
                    var cancellationTokenSource = (CancellationTokenSource)ctx[CancellationTokenSourceKey];
                    var isFatal = ex is NotFoundException
                        or AuthorizationException
                        or ForbiddenException and not (AbuseException or RateLimitExceededException);
                    if (isFatal)
                    {
                        AnsiConsole.MarkupLine($"[red]{ex.GetType().Name}: {ex.Message.EscapeMarkup()}[/]");
                        if (ex is ApiException { HttpResponse: not null } apiEx &&
                            apiEx.HttpResponse.Headers.TryGetValue("X-Accepted-GitHub-Permissions", out var permissions))
                        {
                            AnsiConsole.MarkupLine($"[red]Required permissions: {permissions.EscapeMarkup()}[/]");
                        }

                        cancellationTokenSource.Cancel();
                        return Task.CompletedTask;
                    }

                    var message = ex.InnerException != null
                        ? $"{ex.Message} ({ex.InnerException.Message})"
                        : ex.Message;
                    AnsiConsole.MarkupLine(
                        $"[grey]Retry {retryCount} in {wait.TotalSeconds:0}s after {ex.GetType().Name}: {message.EscapeMarkup()}[/]");

                    return Task.CompletedTask;
                });
        
    public static async Task<T> WithRetry<T>(
        this GitHubClient client,
        Func<GitHubClient, Task<T>> operation)
    {
        var trappedClient = client;
        var cancellationTokenSource = new CancellationTokenSource();
        var policyContext = new Context("RetryContext") 
        {
            { CancellationTokenSourceKey, cancellationTokenSource }, 
        };
        try
        {
            return await Retry.ExecuteAsync(
                async (_, _) => await operation(trappedClient),
                policyContext,
                cancellationTokenSource.Token);
        }
        catch (OperationCanceledException) when (cancellationTokenSource.IsCancellationRequested)
        {
            // a fatal error was already reported in the retry-handler.
            throw new GitHubAdapter.ExecutionAbortedException(3);
        }
    }
}