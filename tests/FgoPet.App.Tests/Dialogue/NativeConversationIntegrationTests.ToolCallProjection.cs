using FgoPet.App.Dialogue;
using FgoPet.Core.Dialogue;
using FgoPet.Dialogue.Contracts;
using FgoPet.Extensibility;
using Xunit;

namespace FgoPet.App.Tests.Dialogue;

public sealed partial class NativeConversationIntegrationTests
{
    [Fact]
    public Task Live_native_tool_calls_stream_active_list_then_move_to_turn_and_hydrate_from_store() => RunInputChatTest(async () =>
    {
        var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var provider = new ScriptedProvider(
            ProviderTurn.Call("fixture.read", "call-read-1", "{}"),
            ProviderTurn.BlockedFinal("已读取完成。", gate));
        var tool = new RecordingTool(ToolEffect.ReadOnly);
        await using var host = await TestHost.CreateAsync(provider, tool, new RecordingObserver());

        using var viewModel = new ConversationViewModel(host.Orchestrator, host.Settings);
        viewModel.SetActiveServant(RoleId);
        using var session = new ChatWebSession(viewModel, new InputChatHost());

        viewModel.InputText = "帮我读取一次";
        var sendTask = viewModel.SendCommand.ExecuteAsync(null);

        try
        {
            var deadline = DateTime.UtcNow.AddSeconds(4);
            while (DateTime.UtcNow < deadline && viewModel.ActiveToolCalls.Count == 0)
            {
                await Task.Delay(15);
            }

            Assert.True(viewModel.ActiveToolCalls.Count > 0,
                $"Timed out waiting for active tool calls. IsStreaming={viewModel.IsStreaming}, Error={viewModel.ErrorText}, TurnCount={viewModel.Turns.Count}, ToolCallsRecorded={tool.Invocations.Count}, Requests={provider.Requests.Count}");

            // Active tool call must surface while no assistant turn has started streaming text yet.
            var liveSnapshot = session.ReadSnapshot();
            var liveTool = Assert.Single(liveSnapshot.Conversation.ActiveToolCalls!);
            Assert.Equal("fixture.read", liveTool.Name);
            Assert.DoesNotContain(liveSnapshot.Conversation.Turns, t => t.Role == "assistant");
        }
        finally
        {
            gate.TrySetResult(true);
        }

        await sendTask.WaitAsync(TimeSpan.FromSeconds(4));

        var completedSnapshot = session.ReadSnapshot();
        Assert.Null(completedSnapshot.Conversation.ActiveToolCalls);
        var finalAssistant = Assert.Single(completedSnapshot.Conversation.Turns, t => t.Role == "assistant" && !t.IsStreaming);
        Assert.Contains("已读取完成。", finalAssistant.Text, StringComparison.Ordinal);
        var completedTool = Assert.Single(finalAssistant.ToolCalls!);
        Assert.Equal("fixture.read", completedTool.Name);
        Assert.Equal("complete", completedTool.Status);
        Assert.False(string.IsNullOrWhiteSpace(completedTool.DurationText));

        // Opening the conversation in a fresh view model must hydrate persisted tool calls asynchronously.
        var conversationId = viewModel.CurrentConversationId;
        Assert.False(string.IsNullOrWhiteSpace(conversationId));

        using var reopened = new ConversationViewModel(host.Orchestrator, host.Settings);
        reopened.SetActiveServant(RoleId);
        reopened.FilterHistoryByProject = false;
        reopened.SetActiveConversation(conversationId);

        var hydrateDeadline = DateTime.UtcNow.AddSeconds(4);
        while (DateTime.UtcNow < hydrateDeadline &&
               !reopened.Turns.Any(t => t.Role == ChatMessageRole.Assistant && t.ToolCalls.Count > 0))
        {
            await Task.Delay(15);
        }

        var hydratedAssistant = Assert.Single(reopened.Turns, t => t.Role == ChatMessageRole.Assistant);
        var hydratedTool = Assert.Single(hydratedAssistant.ToolCalls);
        Assert.Equal("fixture.read", hydratedTool.Name);
        Assert.Equal(ConversationToolCallStatus.Completed, hydratedTool.Status);
    });
}
