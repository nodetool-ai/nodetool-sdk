using Nodetool.SDK.VL.Factories;
using Nodetool.SDK.VL.Models;
using Nodetool.SDK.Workflows;
using Xunit;

namespace Nodetool.SDK.VL.UnitTests;

public class WorkflowNodeFactoryTests
{
    [Fact]
    public void InterfaceIdentity_IsStableForWorkflowImplementationChanges()
    {
        var first = CreateWorkflow("revision-1", "interface-1", "prompt");
        var second = CreateWorkflow("revision-2", "interface-1", "prompt");

        Assert.Equal(
            WorkflowNodeFactory.CreateInterfaceIdentityToken(first),
            WorkflowNodeFactory.CreateInterfaceIdentityToken(second));
    }

    [Fact]
    public void InterfaceIdentity_ChangesWhenPinsChange()
    {
        var first = CreateWorkflow("revision-1", "interface-1", "prompt");
        var second = CreateWorkflow("revision-2", "interface-2", "text");

        Assert.NotEqual(
            WorkflowNodeFactory.CreateInterfaceIdentityToken(first),
            WorkflowNodeFactory.CreateInterfaceIdentityToken(second));
    }

    private static WorkflowDetail CreateWorkflow(
        string revision,
        string interfaceEtag,
        string inputName)
    {
        var stringType = new WorkflowTypeDescriptor(
            "string",
            Optional: false,
            TypeName: null,
            Values: [],
            TypeArguments: []);
        return new WorkflowDetail(new WorkflowDescriptor(
            Id: "workflow-1",
            Name: "Test Workflow",
            Description: "",
            Revision: revision,
            RegistryRevision: 1,
            RunMode: "workflow",
            InterfaceVersion: 1,
            InterfaceEtag: interfaceEtag,
            InterfaceSource: "server",
            Inputs:
            [
                new WorkflowInputDescriptor(
                    "input-1",
                    inputName,
                    "",
                    stringType,
                    Required: true,
                    DefaultValue: null,
                    Minimum: null,
                    Maximum: null)
            ],
            Outputs:
            [
                new WorkflowOutputDescriptor(
                    "output-1",
                    "result",
                    "",
                    stringType,
                    Stream: false)
            ],
            Diagnostics: []));
    }
}
