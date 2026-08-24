using Nodetool.SDK.Execution;

namespace Nodetool.SDK.Tests.Execution;

public sealed class WorkflowExecutionOptionsTests
{
    [Fact]
    public void SdkDefault_DisablesDurableRunAndAssetPersistence()
    {
        var options = new WorkflowExecutionOptions();

        Assert.Equal(WorkflowPersistence.None, options.Persistence);
        Assert.Equal(
            WorkflowAssetPersistence.Temporary,
            options.AssetPersistence);
    }

    [Fact]
    public void ServerDefault_RemainsDurableJobPersistence()
    {
        var options = new WorkflowExecutionOptions(
            WorkflowPersistence.Job,
            WorkflowEventDetail.Full,
            WorkflowAssetPersistence.Temporary);

        Assert.True(
            WorkflowExecutionOptionNegotiator.IsServerDefault(options));
        Assert.False(
            WorkflowExecutionOptionNegotiator.IsServerDefault(
                new WorkflowExecutionOptions()));
    }
}
