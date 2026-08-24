using Nodetool.SDK.Api.Models;

namespace Nodetool.SDK.Execution;

/// <summary>
/// Host-neutral request to execute one workflow.
/// </summary>
public sealed record WorkflowInvocation(
    string WorkflowId,
    IReadOnlyDictionary<string, object?> Inputs,
    TimeSpan? Timeout = null,
    bool RetainOutputs = true,
    WorkflowExecutionOptions? ExecutionOptions = null)
{
    public WorkflowInvocation(string workflowId)
        : this(
            workflowId,
            new Dictionary<string, object?>(StringComparer.Ordinal),
            null,
            true,
            null)
    {
    }
}

/// <summary>
/// Additive server execution preferences. SDK runs default to no durable job
/// history and temporary asset handling. Select <see cref="WorkflowPersistence.Job"/>
/// when a run should appear in NodeTool's job history.
/// </summary>
public sealed record WorkflowExecutionOptions(
    WorkflowPersistence Persistence = WorkflowPersistence.None,
    WorkflowEventDetail EventDetail = WorkflowEventDetail.Full,
    WorkflowAssetPersistence AssetPersistence =
        WorkflowAssetPersistence.Temporary);

public enum WorkflowPersistence
{
    /// <summary>
    /// Keep only the live, reconnectable in-memory execution session. No job
    /// row or graph is written to NodeTool's database.
    /// </summary>
    None,

    /// <summary>
    /// Persist the run and its graph in NodeTool's job history.
    /// </summary>
    Job
}

public enum WorkflowEventDetail
{
    Full,
    Outputs,
    Terminal
}

public enum WorkflowAssetPersistence
{
    Auto,
    Temporary
}

public static class WorkflowExecutionOptionNegotiator
{
    /// <summary>
    /// Whether omitting execution_options produces the requested behavior on
    /// the server. NodeTool's wire default remains durable job persistence so
    /// the main application keeps its existing behavior.
    /// </summary>
    public static bool IsServerDefault(WorkflowExecutionOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return options == new WorkflowExecutionOptions(
            WorkflowPersistence.Job,
            WorkflowEventDetail.Full,
            WorkflowAssetPersistence.Temporary);
    }

    public static void EnsureSupported(
        SdkCapabilitiesResponse capabilities,
        WorkflowExecutionOptions options)
    {
        ArgumentNullException.ThrowIfNull(capabilities);
        ArgumentNullException.ThrowIfNull(options);
        var support = capabilities.ExecutionOptions ??
            throw new NotSupportedException(
                "The server does not advertise SDK execution options.");
        EnsureValue(
            support.Persistence,
            options.Persistence == WorkflowPersistence.None
                ? "session"
                : "job",
            "persistence");
        EnsureValue(
            support.EventDetail,
            options.EventDetail switch
            {
                WorkflowEventDetail.Outputs => "outputs",
                WorkflowEventDetail.Terminal => "terminal",
                _ => "full"
            },
            "event_detail");
        EnsureValue(
            support.AssetPersistence,
            options.AssetPersistence == WorkflowAssetPersistence.Temporary
                ? "temporary"
                : "auto",
            "asset_persistence");
    }

    private static void EnsureValue(
        IReadOnlyCollection<string> supported,
        string requested,
        string option)
    {
        if (!supported.Contains(requested, StringComparer.Ordinal))
        {
            throw new NotSupportedException(
                $"The server does not support execution option " +
                $"'{option}={requested}'.");
        }
    }
}

/// <summary>
/// Determines how a controller handles a request made while another invocation
/// is active. Queued policies coalesce requests and retain only the latest one.
/// </summary>
public enum WorkflowStartPolicy
{
    Reject,
    QueueLatest,
    CancelAndRestart
}
