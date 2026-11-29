using System.IO;
using System.Text.Json;
using FgoPet.App.Bootstrap;
using FgoPet.App.Runtime;
using FgoPet.App.Stage;
using FgoPet.Core.Portraits;
using FgoPet.Kernel.Companion;
using FgoPet.StageRpc;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FgoPet.Windows.Tests.Dialogue;

public sealed class StagePerformanceRoutesTests
{
    [Fact]
    public async Task Stage_performance_rejects_frame_control_and_untrusted_audio_but_applies_semantic_expression()
    {
        await StaRunner.RunAsync(async () =>
        {
            const string roleId = "official.mash";
            await using var provider = new ServiceCollection().AddFgoPet([]).BuildServiceProvider();
            var runtime = provider.GetRequiredService<AppRuntime>();
            var presentation = provider.GetRequiredService<CompanionPresentation>();
            var routes = provider.GetRequiredService<StagePerformanceRoutes>();
            runtime.SetActiveRole(new(roleId, "casual", "1.0.0", "mash_kyrielight"));
            var adapter = new StageAdapterConnection("test", "Test", "1.0", "test", StageAdapterTier.L2,
                new(true, true, true, false, null, false, false, false, true, new(true, false, false, false)),
                null, null);
            var frame = await routes.ExecuteAsync(new("stage.perform", JsonSerializer.SerializeToElement(new
            {
                correlationId = "frame", roleId, actionId = "blink",
            }), adapter), CancellationToken.None);
            Assert.Equal("INVALID_REQUEST", frame.Error?.Code);
            Assert.Null(presentation.Current);

            string outside = Path.GetTempFileName();
            try
            {
                var response = await routes.ExecuteAsync(new("stage.perform", JsonSerializer.SerializeToElement(new
                {
                    correlationId = "semantic", roleId, emotion = "happy",
                    speech = new { speechId = "sp", format = "wav", filePath = outside },
                }), adapter), CancellationToken.None);
                Assert.Equal("AUDIO_FORMAT_UNSUPPORTED", response.Error?.Code);
                Assert.Equal(ExpressionSemantic.Happy, presentation.Current?.Expression);
                Assert.True(File.Exists(outside));
            }
            finally { File.Delete(outside); }
        });
    }
}
