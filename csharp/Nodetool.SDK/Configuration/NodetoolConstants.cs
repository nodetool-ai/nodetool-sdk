using Nodetool.SDK.Api.Wire;

namespace Nodetool.SDK.Configuration;

/// <summary>
/// Constants for Nodetool API endpoints and fixed values
/// </summary>
public static class NodetoolConstants
{
    /// <summary>
    /// API endpoint paths
    /// </summary>
    public static class Endpoints
    {
        public const string Health = "/api/health";
        public const string SdkCapabilitiesV1 =
            SdkV1WireContract.GetCapabilitiesPath;
        public const string SdkPreflightV1 =
            SdkV1WireContract.PreflightWorkflowPath;
        public const string SdkModelsV1 = SdkV1WireContract.ListModelsPath;
        public const string SdkModelDownloadsV1 =
            SdkV1WireContract.ListModelDownloadsPath;
        public const string SdkModelDownloadCancelV1 =
            SdkV1WireContract.CancelModelDownloadPath;

        // Node operations
        public const string NodesMetadata = "/api/nodes/metadata";
        public const string NodeTypeInventoryV1 =
            SdkV1WireContract.GetNodeTypeInventoryPath;
        
        // Workflow operations  
        /// <summary>No trailing slash — avoids 404 on servers that distinguish exact paths.</summary>
        public const string Workflows = "/api/workflows";
        public const string WorkflowById = "/api/workflows/{0}";
        public const string WorkflowSummariesV1 =
            SdkV1WireContract.ListWorkflowSummariesPath;
        public const string WorkflowInterfaceV1 =
            SdkV1WireContract.GetWorkflowInterfaceFormat + "?version=1";
        public const string WorkflowInterfacesV1 =
            SdkV1WireContract.GetWorkflowInterfacesPath;
        
        // Asset operations
        public const string Assets = "/api/assets/";
        public const string TemporaryAssetUploadV1 =
            SdkV1WireContract.UploadTemporaryAssetPath;
        public const string AssetById = "/api/assets/{0}";
        public const string AssetDownload = "/api/assets/{0}/download";
        
        // Job operations
        public const string JobById = "/api/jobs/{0}";
        public const string JobCancel = "/api/jobs/{0}/cancel";
    }
    
    /// <summary>
    /// Default configuration values
    /// </summary>
    public static class Defaults
    {
        // NodeTool binds its local server to IPv4. Using "localhost" is not
        // equivalent on Windows because it can resolve to ::1 first.
        public const string BaseUrl = "http://127.0.0.1:7777";
        public const string WorkerUrl = "ws://127.0.0.1:7777";
        public const int TimeoutSeconds = 30;
        public const string UserAgent = "Nodetool.SDK/1.0";
        public const int CacheValidTimeMinutes = 5;
    }
    
    /// <summary>
    /// HTTP content types
    /// </summary>
    public static class ContentTypes
    {
        public const string Json = "application/json";
        public const string MultipartFormData = "multipart/form-data";
    }
    
    /// <summary>
    /// Schema and type constants
    /// </summary>
    public static class Schema
    {
        public const string ObjectType = "object";
        public const string ArrayType = "array";
        public const string StringType = "string";
        public const string IntegerType = "integer";
        public const string NumberType = "number";
        public const string BooleanType = "boolean";
    }
}
