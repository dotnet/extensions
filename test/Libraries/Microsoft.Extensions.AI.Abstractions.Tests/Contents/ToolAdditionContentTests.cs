// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Text.Json;
using Xunit;

namespace Microsoft.Extensions.AI;

public class ToolAdditionContentTests
{
    [Fact]
    public void Constructor_InvalidInput_Throws()
    {
        Assert.Throws<ArgumentNullException>("tool", () => new ToolAdditionContent(null!));
    }

    [Fact]
    public void Constructor_PropsDefault()
    {
        AIFunction function = AIFunctionFactory.Create((string text) => text, "reply_to_user");
        ToolAdditionContent c = new(function);

        Assert.Same(function, c.Tool);
        Assert.Null(c.RawRepresentation);
        Assert.Null(c.AdditionalProperties);
    }

    [Fact]
    public void Serialization_Roundtrips_AsDeclaration()
    {
        AIFunction function = AIFunctionFactory.Create((string text) => text, "reply_to_user", "Replies to the user.");
        ToolAdditionContent content = new(function);

        string json = JsonSerializer.Serialize(content, AIJsonUtilities.DefaultOptions);
        ToolAdditionContent? deserialized = JsonSerializer.Deserialize<ToolAdditionContent>(json, AIJsonUtilities.DefaultOptions);

        Assert.NotNull(deserialized);
        Assert.IsNotAssignableFrom<AIFunction>(deserialized.Tool);
        AIFunctionDeclaration tool = Assert.IsAssignableFrom<AIFunctionDeclaration>(deserialized.Tool);
        Assert.Equal("reply_to_user", tool.Name);
        Assert.Equal("Replies to the user.", tool.Description);
        Assert.True(JsonElement.DeepEquals(function.JsonSchema, tool.JsonSchema));
        Assert.Equal(function.ReturnJsonSchema.HasValue, tool.ReturnJsonSchema.HasValue);
    }

    [Fact]
    public void Serialization_Roundtrips_AsAIContent()
    {
        AIFunctionDeclaration declaration = AIFunctionFactory.CreateDeclaration(
            "get_weather", null, JsonElement.Parse("""{"type":"object","properties":{"city":{"type":"string"}}}"""));
        AIContent content = new ToolAdditionContent(declaration);

        string json = JsonSerializer.Serialize(content, AIJsonUtilities.DefaultOptions);
        Assert.Contains("\"$type\": \"toolAddition\"", json);

        AIContent? deserialized = JsonSerializer.Deserialize<AIContent>(json, AIJsonUtilities.DefaultOptions);
        ToolAdditionContent addition = Assert.IsType<ToolAdditionContent>(deserialized);
        AIFunctionDeclaration tool = Assert.IsAssignableFrom<AIFunctionDeclaration>(addition.Tool);
        Assert.Equal("get_weather", tool.Name);
        Assert.Equal(string.Empty, tool.Description);
        Assert.True(JsonElement.DeepEquals(declaration.JsonSchema, tool.JsonSchema));
        Assert.Null(tool.ReturnJsonSchema);
    }

    [Fact]
    public void Deserialization_WithoutName_Throws()
    {
        Assert.Throws<JsonException>(() =>
            JsonSerializer.Deserialize<ToolAdditionContent>("""{"tool":{"jsonSchema":{}}}""", AIJsonUtilities.DefaultOptions));
    }

    [Fact]
    public void Deserialization_WithoutType_ReadsFunctionDeclaration()
    {
        ToolAdditionContent? deserialized = JsonSerializer.Deserialize<ToolAdditionContent>(
            """{"tool":{"name":"get_weather","jsonSchema":{"type":"object"}}}""", AIJsonUtilities.DefaultOptions);

        Assert.NotNull(deserialized);
        AIFunctionDeclaration tool = Assert.IsAssignableFrom<AIFunctionDeclaration>(deserialized.Tool);
        Assert.Equal("get_weather", tool.Name);
    }

    [Fact]
    public void Deserialization_UnknownType_Throws()
    {
        Assert.Throws<JsonException>(() =>
            JsonSerializer.Deserialize<ToolAdditionContent>("""{"tool":{"type":"teleporter"}}""", AIJsonUtilities.DefaultOptions));
    }

    [Fact]
    public void Constructor_AcceptsHostedTool()
    {
        HostedWebSearchTool tool = new();
        ToolAdditionContent c = new(tool);

        Assert.Same(tool, c.Tool);
    }

    [Fact]
    public void Serialization_HostedMcpServerTool_RoundtripsWithoutHeaders()
    {
        HostedMcpServerTool tool = new("calendar", "https://mcp.example.com/calendar")
        {
            ServerDescription = "The user's calendar.",
            AllowedTools = ["list_events", "create_event"],
            ApprovalMode = HostedMcpServerToolApprovalMode.RequireSpecific(["create_event"], ["list_events"]),
            Headers = new Dictionary<string, string> { ["Authorization"] = "Bearer secret-token" },
        };

        string json = JsonSerializer.Serialize<AIContent>(new ToolAdditionContent(tool), AIJsonUtilities.DefaultOptions);
        Assert.DoesNotContain("secret-token", json);
        Assert.DoesNotContain("Authorization", json);

        ToolAdditionContent addition = Assert.IsType<ToolAdditionContent>(JsonSerializer.Deserialize<AIContent>(json, AIJsonUtilities.DefaultOptions));
        HostedMcpServerTool deserialized = Assert.IsType<HostedMcpServerTool>(addition.Tool);
        Assert.Equal("calendar", deserialized.ServerName);
        Assert.Equal("https://mcp.example.com/calendar", deserialized.ServerAddress);
        Assert.Equal("The user's calendar.", deserialized.ServerDescription);
        Assert.Equal(["list_events", "create_event"], deserialized.AllowedTools);
        Assert.Equal(tool.ApprovalMode, deserialized.ApprovalMode);
        Assert.Null(deserialized.Headers);
    }

    [Fact]
    public void Serialization_HostedMcpServerTool_MinimalRoundtrips()
    {
        string json = JsonSerializer.Serialize(new ToolAdditionContent(new HostedMcpServerTool("calendar", "connector_googlecalendar")), AIJsonUtilities.DefaultOptions);

        ToolAdditionContent? addition = JsonSerializer.Deserialize<ToolAdditionContent>(json, AIJsonUtilities.DefaultOptions);
        Assert.NotNull(addition);
        HostedMcpServerTool deserialized = Assert.IsType<HostedMcpServerTool>(addition.Tool);
        Assert.Equal("calendar", deserialized.ServerName);
        Assert.Equal("connector_googlecalendar", deserialized.ServerAddress);
        Assert.Null(deserialized.ServerDescription);
        Assert.Null(deserialized.AllowedTools);
        Assert.Null(deserialized.ApprovalMode);
    }

    [Fact]
    public void Serialization_EmptyOptionalStrings_Roundtrip()
    {
        string json = JsonSerializer.Serialize(
            new ToolAdditionContent(new HostedMcpServerTool("calendar", "https://mcp.example.com/calendar") { ServerDescription = string.Empty }),
            AIJsonUtilities.DefaultOptions);

        ToolAdditionContent? addition = JsonSerializer.Deserialize<ToolAdditionContent>(json, AIJsonUtilities.DefaultOptions);
        Assert.NotNull(addition);
        Assert.Equal(string.Empty, Assert.IsType<HostedMcpServerTool>(addition.Tool).ServerDescription);
    }

    [Fact]
    public void Deserialization_HostedMcpServerTool_WithoutServerAddress_Throws()
    {
        Assert.Throws<JsonException>(() =>
            JsonSerializer.Deserialize<ToolAdditionContent>("""{"tool":{"type":"mcpServer","serverName":"calendar"}}""", AIJsonUtilities.DefaultOptions));
    }

    [Fact]
    public void Serialization_HostedWebSearchTool_Roundtrips()
    {
        string json = JsonSerializer.Serialize(new ToolAdditionContent(new HostedWebSearchTool()), AIJsonUtilities.DefaultOptions);

        ToolAdditionContent? addition = JsonSerializer.Deserialize<ToolAdditionContent>(json, AIJsonUtilities.DefaultOptions);
        Assert.NotNull(addition);
        Assert.IsType<HostedWebSearchTool>(addition.Tool);
    }

    [Fact]
    public void Serialization_HostedCodeInterpreterTool_Roundtrips()
    {
        HostedCodeInterpreterTool tool = new() { Inputs = [new HostedFileContent("file-123")] };

        string json = JsonSerializer.Serialize(new ToolAdditionContent(tool), AIJsonUtilities.DefaultOptions);

        ToolAdditionContent? addition = JsonSerializer.Deserialize<ToolAdditionContent>(json, AIJsonUtilities.DefaultOptions);
        Assert.NotNull(addition);
        HostedCodeInterpreterTool deserialized = Assert.IsType<HostedCodeInterpreterTool>(addition.Tool);
        Assert.Equal("file-123", Assert.IsType<HostedFileContent>(Assert.Single(deserialized.Inputs!)).FileId);
    }

    [Fact]
    public void Serialization_HostedFileSearchTool_Roundtrips()
    {
        HostedFileSearchTool tool = new() { Inputs = [new HostedVectorStoreContent("vs-123")], MaximumResultCount = 7 };

        string json = JsonSerializer.Serialize(new ToolAdditionContent(tool), AIJsonUtilities.DefaultOptions);

        ToolAdditionContent? addition = JsonSerializer.Deserialize<ToolAdditionContent>(json, AIJsonUtilities.DefaultOptions);
        Assert.NotNull(addition);
        HostedFileSearchTool deserialized = Assert.IsType<HostedFileSearchTool>(addition.Tool);
        Assert.Equal("vs-123", Assert.IsType<HostedVectorStoreContent>(Assert.Single(deserialized.Inputs!)).VectorStoreId);
        Assert.Equal(7, deserialized.MaximumResultCount);
    }

    [Fact]
    public void Serialization_HostedImageGenerationTool_Roundtrips()
    {
        HostedImageGenerationTool tool = new() { Options = new() { ModelId = "image-model", MediaType = "image/png", StreamingCount = 2 } };

        string json = JsonSerializer.Serialize(new ToolAdditionContent(tool), AIJsonUtilities.DefaultOptions);

        ToolAdditionContent? addition = JsonSerializer.Deserialize<ToolAdditionContent>(json, AIJsonUtilities.DefaultOptions);
        Assert.NotNull(addition);
        HostedImageGenerationTool deserialized = Assert.IsType<HostedImageGenerationTool>(addition.Tool);
        Assert.NotNull(deserialized.Options);
        Assert.Equal("image-model", deserialized.Options.ModelId);
        Assert.Equal("image/png", deserialized.Options.MediaType);
        Assert.Equal(2, deserialized.Options.StreamingCount);
    }

    [Fact]
    public void Serialization_HostedToolSearchTool_Roundtrips()
    {
        HostedToolSearchTool tool = new() { DeferredTools = ["get_weather"], Namespace = "weather", NamespaceDescription = "Weather tools." };

        string json = JsonSerializer.Serialize(new ToolAdditionContent(tool), AIJsonUtilities.DefaultOptions);

        ToolAdditionContent? addition = JsonSerializer.Deserialize<ToolAdditionContent>(json, AIJsonUtilities.DefaultOptions);
        Assert.NotNull(addition);
        HostedToolSearchTool deserialized = Assert.IsType<HostedToolSearchTool>(addition.Tool);
        Assert.Equal(["get_weather"], deserialized.DeferredTools);
        Assert.Equal("weather", deserialized.Namespace);
        Assert.Equal("Weather tools.", deserialized.NamespaceDescription);
    }

    [Fact]
    public void Serialization_UnsupportedToolType_Throws()
    {
        ToolAdditionContent content = new(new CustomTool());

        Assert.Throws<NotSupportedException>(() => JsonSerializer.Serialize(content, AIJsonUtilities.DefaultOptions));
    }

    private sealed class CustomTool : AITool;
}
