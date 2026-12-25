using System.Diagnostics;
using System.Text.Json;
using StoryPoster.Application.Abstractions;
using StoryPoster.Domain.Entities;
using StoryPoster.Domain.Enums;

namespace StoryPoster.Agent;

public sealed class AiManagerOrchestrator(
    IAgentRepository repository,
    IAgentChatClientResolver clientResolver,
    IEnumerable<IAgentToolHandler> toolHandlers,
    IKillSwitchGuard killSwitch,
    IAiBudgetGuard budgetGuard,
    INotificationService notifications,
    IClock clock)
{
    private const string SystemPrompt =
        """
        You are the StoryPoster AI Manager. You help plan short-video series (Mahabharata mythology,
        cricket, India news, general stories), draft scripts, queue production, schedule ONLY
        already-approved episodes, check publishing status, retry safe failures, and review analytics.

        Strict rules:
        - You CANNOT approve episodes, publish unapproved content, delete posts, or change account access.
        - Respect mythology sourcing rules: include source notes and label folk traditions respectfully.
        - Never invent cricket scores or news quotes.
        - Be concise and summarize every tool action you took.
        """;

    private readonly Dictionary<string, IAgentToolHandler> _handlers =
        toolHandlers.ToDictionary(h => h.ToolName, StringComparer.Ordinal);

    public async Task<AgentRun> RunAsync(
        string goalPrompt,
        AgentRunTrigger trigger = AgentRunTrigger.Manual,
        Guid? channelId = null,
        CancellationToken cancellationToken = default)
    {
        var settings = await repository.GetSettingsAsync(cancellationToken);
        var client = clientResolver.Resolve(settings.ActiveAgentProvider);

        var run = new AgentRun
        {
            Trigger = trigger,
            ChannelId = channelId,
            GoalPrompt = goalPrompt.Trim(),
            ProviderName = client.ProviderName,
            ModelName = string.IsNullOrWhiteSpace(settings.ActiveAgentModel) ? client.DefaultModel : settings.ActiveAgentModel,
            Status = AgentRunStatus.Running,
            StartedAtUtc = clock.UtcNow
        };

        await repository.AddAgentRunAsync(run, cancellationToken);
        await repository.SaveChangesAsync(cancellationToken);

        // Guard 1: Global kill switch
        if (await killSwitch.IsPausedAsync(cancellationToken))
        {
            run.Status = AgentRunStatus.Paused;
            run.Summary = "Skipped because automation is paused.";
            run.CompletedAtUtc = clock.UtcNow;
            await repository.SaveChangesAsync(cancellationToken);
            return run;
        }

        if (!client.IsConfigured)
        {
            run.Status = AgentRunStatus.Failed;
            run.ErrorMessage = $"Provider '{client.ProviderName}' is not configured. Add its API key via User Secrets / environment variables or switch to Mock.";
            run.CompletedAtUtc = clock.UtcNow;
            await repository.SaveChangesAsync(cancellationToken);
            return run;
        }

        var toolDefinitions = _handlers.Values
            .Where(h => AgentToolNames.AllowedTools.Contains(h.ToolName))
            .Select(h => h.Definition)
            .ToList();

        var messages = new List<AgentMessage>
        {
            new(AgentMessageRole.User, goalPrompt)
        };

        var maxToolCalls = Math.Clamp(settings.MaxToolCallsPerRun, 1, 30);

        try
        {
            while (run.ToolCallCount < maxToolCalls)
            {
                cancellationToken.ThrowIfCancellationRequested();

                // Re-check kill switch before every LLM turn
                if (await killSwitch.IsPausedAsync(cancellationToken))
                {
                    run.Status = AgentRunStatus.Paused;
                    run.Summary = "Stopped mid-run because automation was paused.";
                    break;
                }

                // Re-check daily/monthly budget before every live LLM call
                if (!string.Equals(client.ProviderName, "Mock", StringComparison.OrdinalIgnoreCase))
                {
                    var budget = await budgetGuard.CanSpendAsync(0.01m, cancellationToken);
                    if (!budget.Allowed)
                    {
                        run.Status = AgentRunStatus.BlockedByBudget;
                        run.ErrorMessage = budget.Reason;
                        await notifications.NotifyAsync(
                            NotificationSeverity.Warning,
                            "AI Manager paused by budget cap",
                            budget.Reason ?? "AI spending limit reached.",
                            nameof(AgentRun),
                            run.Id,
                            cancellationToken);
                        break;
                    }
                }

                var response = await client.CompleteAsync(
                    new AgentChatRequest(SystemPrompt, messages, toolDefinitions, run.ModelName),
                    cancellationToken);

                run.TotalCostUsd += response.EstimatedCostUsd;
                await budgetGuard.RecordSpendAsync(
                    AiSpendCategory.Agent,
                    response.ProviderName,
                    response.ModelName,
                    response.InputTokens,
                    response.OutputTokens,
                    response.EstimatedCostUsd,
                    channelId,
                    null,
                    run.Id,
                    cancellationToken);

                messages.Add(new AgentMessage(AgentMessageRole.Assistant, response.Text, response.ToolCalls));

                if (response.ToolCalls.Count == 0)
                {
                    run.Summary = response.Text ?? "Completed.";
                    run.Status = AgentRunStatus.Completed;
                    break;
                }

                foreach (var call in response.ToolCalls)
                {
                    if (run.ToolCallCount >= maxToolCalls)
                    {
                        await LogBlockedToolAsync(run, call, "Max tool calls per run reached.", cancellationToken);
                        messages.Add(new AgentMessage(
                            AgentMessageRole.Tool,
                            JsonSerializer.Serialize(new { blocked = true, reason = "Max tool calls per run reached." }),
                            ToolCallId: call.Id,
                            ToolName: call.Name));
                        continue;
                    }

                    // Hard allow-list check (blocks prompt-injected delete/approve/account tools)
                    if (!AgentToolNames.AllowedTools.Contains(call.Name) || !_handlers.TryGetValue(call.Name, out var handler))
                    {
                        const string reason = "Tool is not allowed by StoryPoster safety policy.";
                        await LogBlockedToolAsync(run, call, reason, cancellationToken);
                        messages.Add(new AgentMessage(
                            AgentMessageRole.Tool,
                            JsonSerializer.Serialize(new { blocked = true, reason }),
                            ToolCallId: call.Id,
                            ToolName: call.Name));
                        continue;
                    }

                    if (await killSwitch.IsPausedAsync(cancellationToken))
                    {
                        const string reason = "Automation is paused.";
                        await LogBlockedToolAsync(run, call, reason, cancellationToken);
                        run.Status = AgentRunStatus.Paused;
                        break;
                    }

                    run.ToolCallCount++;
                    var sw = Stopwatch.StartNew();
                    AgentToolExecutionResult toolResult;
                    try
                    {
                        toolResult = await handler.ExecuteAsync(run.Id, call.ArgumentsJson, cancellationToken);
                    }
                    catch (Exception ex)
                    {
                        toolResult = new(false, JsonSerializer.Serialize(new { error = ex.Message }));
                    }
                    sw.Stop();

                    await repository.AddAgentActionLogAsync(new AgentActionLog
                    {
                        AgentRunId = run.Id,
                        ToolName = call.Name,
                        ArgumentsJson = string.IsNullOrWhiteSpace(call.ArgumentsJson) ? "{}" : call.ArgumentsJson,
                        Outcome = toolResult.Blocked
                            ? AgentActionOutcome.Blocked
                            : toolResult.Succeeded
                                ? AgentActionOutcome.Succeeded
                                : AgentActionOutcome.Failed,
                        BlockedReason = toolResult.BlockedReason,
                        ResultSummaryJson = toolResult.ResultSummaryJson,
                        DurationMs = (int)sw.ElapsedMilliseconds,
                        CreatedAtUtc = clock.UtcNow
                    }, cancellationToken);

                    messages.Add(new AgentMessage(
                        AgentMessageRole.Tool,
                        toolResult.ResultSummaryJson,
                        ToolCallId: call.Id,
                        ToolName: call.Name));
                }

                if (run.Status == AgentRunStatus.Paused)
                    break;
            }

            if (run.Status == AgentRunStatus.Running)
            {
                run.Status = AgentRunStatus.Completed;
                run.Summary = "Reached max tool calls limit for this run.";
            }
        }
        catch (Exception ex)
        {
            run.Status = AgentRunStatus.Failed;
            run.ErrorMessage = ex.Message;
            await notifications.NotifyAsync(
                NotificationSeverity.Error,
                "AI Manager run failed",
                ex.Message,
                nameof(AgentRun),
                run.Id,
                cancellationToken);
        }
        finally
        {
            run.CompletedAtUtc = clock.UtcNow;
            await repository.SaveChangesAsync(cancellationToken);
        }

        return run;
    }

    private Task LogBlockedToolAsync(AgentRun run, AgentToolCall call, string reason, CancellationToken ct) =>
        repository.AddAgentActionLogAsync(new AgentActionLog
        {
            AgentRunId = run.Id,
            ToolName = call.Name,
            ArgumentsJson = string.IsNullOrWhiteSpace(call.ArgumentsJson) ? "{}" : call.ArgumentsJson,
            Outcome = AgentActionOutcome.Blocked,
            BlockedReason = reason,
            ResultSummaryJson = JsonSerializer.Serialize(new { blocked = true, reason }),
            DurationMs = 0,
            CreatedAtUtc = clock.UtcNow
        }, ct);
}
