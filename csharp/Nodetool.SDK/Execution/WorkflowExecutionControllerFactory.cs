using Nodetool.SDK.Api;
using Nodetool.SDK.Workflows;

namespace Nodetool.SDK.Execution;

/// <summary>
/// Creates a host-neutral workflow controller from an authoritative workflow
/// descriptor and a required SDK capability source.
/// </summary>
public static class WorkflowExecutionControllerFactory
{
    /// <summary>
    /// Creates a controller using a host-owned, normally cached capability
    /// provider.
    /// </summary>
    public static WorkflowExecutionController Create(
        INodeToolExecutionClient executionClient,
        WorkflowDescriptor workflow,
        Func<CancellationToken, Task<Api.Models.SdkCapabilitiesResponse>>
            capabilitiesProvider)
    {
        ArgumentNullException.ThrowIfNull(executionClient);
        ArgumentNullException.ThrowIfNull(workflow);
        ArgumentNullException.ThrowIfNull(capabilitiesProvider);

        return new WorkflowExecutionController(
            executionClient,
            workflow.Outputs,
            capabilitiesProvider);
    }

    /// <summary>
    /// Creates a controller that resolves capabilities from the SDK HTTP API.
    /// </summary>
    public static WorkflowExecutionController Create(
        INodeToolExecutionClient executionClient,
        WorkflowDescriptor workflow,
        Uri apiBaseUrl,
        string? authToken = null,
        HttpClient? httpClient = null)
    {
        ArgumentNullException.ThrowIfNull(executionClient);
        ArgumentNullException.ThrowIfNull(workflow);
        ArgumentNullException.ThrowIfNull(apiBaseUrl);

        async Task<Api.Models.SdkCapabilitiesResponse> GetCapabilitiesAsync(
            CancellationToken cancellationToken)
        {
            using var client = new NodetoolClient(
                apiBaseUrl,
                authToken,
                httpClient);
            return await client.GetSdkCapabilitiesAsync(cancellationToken);
        }

        return new WorkflowExecutionController(
            executionClient,
            workflow.Outputs,
            GetCapabilitiesAsync);
    }
}
