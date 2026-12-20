// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Microsoft.Shared.DiagnosticIds;
using Microsoft.Shared.Diagnostics;

namespace Microsoft.Extensions.AI;

/// <summary>
/// Represents a tool that becomes available to the model at this point in the conversation.
/// </summary>
/// <remarks>
/// <para>
/// Adding a tool to <see cref="ChatOptions.Tools"/> changes the tool definitions at the start of every request,
/// which invalidates any prompt cache built on them. A <see cref="ToolAdditionContent"/> in the chat history instead
/// tells the model about the tool where the content appears, leaving everything before it unchanged.
/// </para>
/// <para>
/// The tool can be a function declaration or a hosted tool, such as a <see cref="HostedMcpServerTool"/>. Which kinds of
/// tool a provider accepts at a position in the conversation varies. When a provider can't take a tool there, the chat
/// client applies the addition to the tool definitions it sends instead.
/// </para>
/// <para>
/// The content only describes the tool to the model. To have a function invoked by a component such as
/// <c>FunctionInvokingChatClient</c>, also add the invocable function to <see cref="ChatOptions.Tools"/>. When a tool's
/// first change in the history is a <see cref="ToolAdditionContent"/>, a chat client that supports positional tool changes
/// leaves the tool out of the tool definitions at the start of the request. A chat client without that support instead
/// applies the changes in the history to the tool definitions it sends.
/// </para>
/// <para>
/// Keep the content in the history unchanged for as long as the conversation continues. Its definition, rather than
/// the one in <see cref="ChatOptions.Tools"/>, is what is sent at its position, so the earlier part of the conversation
/// stays the same from request to request.
/// </para>
/// <para>
/// A tool is identified by its <see cref="AITool.Name"/>, except for a <see cref="HostedMcpServerTool"/>, which is
/// identified by its <see cref="HostedMcpServerTool.ServerName"/>.
/// </para>
/// </remarks>
[Experimental(DiagnosticIds.Experiments.AIToolChanges, UrlFormat = DiagnosticIds.UrlFormat)]
[DebuggerDisplay("Tool = {Tool.Name}")]
public sealed class ToolAdditionContent : AIContent
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ToolAdditionContent"/> class.
    /// </summary>
    /// <param name="tool">The tool that becomes available.</param>
    /// <exception cref="ArgumentNullException"><paramref name="tool"/> is <see langword="null"/>.</exception>
    [JsonConstructor]
    public ToolAdditionContent(AITool tool)
    {
        Tool = Throw.IfNull(tool);
    }

    /// <summary>
    /// Gets the tool that becomes available.
    /// </summary>
    /// <remarks>
    /// <para>
    /// When the content is serialized, only the following is written:
    /// </para>
    /// <list type="bullet">
    /// <item><description>
    /// For an <see cref="AIFunctionDeclaration"/>: its name, description and JSON schemas. A deserialized content carries a
    /// declaration that can't be invoked.
    /// </description></item>
    /// <item><description>
    /// For a <see cref="HostedMcpServerTool"/>: its configuration, without <see cref="HostedMcpServerTool.Headers"/>, so that
    /// credentials don't end up in a serialized chat history. To connect to a server that needs them after deserialization,
    /// set <see cref="HostedMcpServerTool.Headers"/> on the deserialized tool.
    /// </description></item>
    /// <item><description>
    /// For a <see cref="HostedWebSearchTool"/>, <see cref="HostedCodeInterpreterTool"/>, <see cref="HostedFileSearchTool"/>,
    /// <see cref="HostedImageGenerationTool"/> or <see cref="HostedToolSearchTool"/>: the properties that type declares.
    /// </description></item>
    /// </list>
    /// <para>
    /// A tool of a type derived from one of these is written as that type. <see cref="AITool.AdditionalProperties"/> isn't
    /// written. A tool of any other type can't be serialized.
    /// </para>
    /// </remarks>
    [JsonConverter(typeof(ToolConverter))]
    public AITool Tool { get; }

    /// <summary>
    /// Provides a <see cref="JsonConverter{AITool}"/> for serializing the <see cref="Tool"/> of a <see cref="ToolAdditionContent"/>:
    /// a function declaration, or the configuration of a hosted tool.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public sealed class ToolConverter : JsonConverter<AITool>
    {
        private const string FunctionType = "function";
        private const string WebSearchType = "webSearch";
        private const string CodeInterpreterType = "codeInterpreter";
        private const string FileSearchType = "fileSearch";
        private const string ImageGenerationType = "imageGeneration";
        private const string McpServerType = "mcpServer";
        private const string ToolSearchType = "toolSearch";

        /// <inheritdoc />
        public override AITool Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType != JsonTokenType.StartObject)
            {
                throw new JsonException("Expected a JSON object for the tool.");
            }

            using var document = JsonDocument.ParseValue(ref reader);
            JsonElement root = document.RootElement;

            // A tool without a type is a function declaration.
            string type = GetString(root, "type") ?? FunctionType;
            return type switch
            {
                FunctionType => AIFunctionFactory.CreateDeclaration(
                    GetRequiredString(root, "name"),
                    GetString(root, "description"),
                    root.TryGetProperty("jsonSchema", out JsonElement schemaElement) ? schemaElement.Clone() : AIJsonUtilities.DefaultJsonSchema,
                    root.TryGetProperty("returnJsonSchema", out JsonElement returnElement) ? returnElement.Clone() : null),

                WebSearchType => new HostedWebSearchTool(),

                CodeInterpreterType => new HostedCodeInterpreterTool
                {
                    Inputs = GetValue<IList<AIContent>>(root, "inputs", options),
                },

                FileSearchType => new HostedFileSearchTool
                {
                    Inputs = GetValue<IList<AIContent>>(root, "inputs", options),
                    MaximumResultCount = root.TryGetProperty("maximumResultCount", out JsonElement countElement) && countElement.ValueKind == JsonValueKind.Number ?
                        countElement.GetInt32() :
                        null,
                },

                ImageGenerationType => new HostedImageGenerationTool
                {
                    Options = GetValue<ImageGenerationOptions>(root, "options", options),
                },

                McpServerType => new HostedMcpServerTool(GetRequiredString(root, "serverName"), GetRequiredString(root, "serverAddress"))
                {
                    ServerDescription = GetString(root, "serverDescription"),
                    AllowedTools = GetValue<IList<string>>(root, "allowedTools", options),
                    ApprovalMode = GetValue<HostedMcpServerToolApprovalMode>(root, "approvalMode", options),
                },

                ToolSearchType => new HostedToolSearchTool
                {
                    DeferredTools = GetValue<IList<string>>(root, "deferredTools", options),
                    Namespace = GetString(root, "namespace"),
                    NamespaceDescription = GetString(root, "namespaceDescription"),
                },

                _ => throw new JsonException($"Unknown tool type '{type}'."),
            };
        }

        /// <inheritdoc />
        public override void Write(Utf8JsonWriter writer, AITool value, JsonSerializerOptions options)
        {
            _ = Throw.IfNull(writer);
            _ = Throw.IfNull(value);

            writer.WriteStartObject();

            switch (value)
            {
                case AIFunctionDeclaration function:
                    writer.WriteString("type", FunctionType);
                    writer.WriteString("name", function.Name);
                    if (!string.IsNullOrEmpty(function.Description))
                    {
                        writer.WriteString("description", function.Description);
                    }

                    writer.WritePropertyName("jsonSchema");
                    function.JsonSchema.WriteTo(writer);
                    if (function.ReturnJsonSchema is { } returnJsonSchema)
                    {
                        writer.WritePropertyName("returnJsonSchema");
                        returnJsonSchema.WriteTo(writer);
                    }

                    break;

                case HostedWebSearchTool:
                    writer.WriteString("type", WebSearchType);
                    break;

                case HostedCodeInterpreterTool codeInterpreter:
                    writer.WriteString("type", CodeInterpreterType);
                    WriteValue(writer, "inputs", codeInterpreter.Inputs, options);
                    break;

                case HostedFileSearchTool fileSearch:
                    writer.WriteString("type", FileSearchType);
                    WriteValue(writer, "inputs", fileSearch.Inputs, options);
                    if (fileSearch.MaximumResultCount is { } maximumResultCount)
                    {
                        writer.WriteNumber("maximumResultCount", maximumResultCount);
                    }

                    break;

                case HostedImageGenerationTool imageGeneration:
                    writer.WriteString("type", ImageGenerationType);
                    WriteValue(writer, "options", imageGeneration.Options, options);
                    break;

                case HostedMcpServerTool mcpServer:
                    // Headers aren't written: they typically hold credentials.
                    writer.WriteString("type", McpServerType);
                    writer.WriteString("serverName", mcpServer.ServerName);
                    writer.WriteString("serverAddress", mcpServer.ServerAddress);
                    WriteString(writer, "serverDescription", mcpServer.ServerDescription);
                    WriteValue(writer, "allowedTools", mcpServer.AllowedTools, options);
                    WriteValue(writer, "approvalMode", mcpServer.ApprovalMode, options);
                    break;

                case HostedToolSearchTool toolSearch:
                    writer.WriteString("type", ToolSearchType);
                    WriteValue(writer, "deferredTools", toolSearch.DeferredTools, options);
                    WriteString(writer, "namespace", toolSearch.Namespace);
                    WriteString(writer, "namespaceDescription", toolSearch.NamespaceDescription);
                    break;

                default:
                    throw new NotSupportedException(
                        $"A tool of type '{value.GetType()}' can't be serialized. A {nameof(ToolAdditionContent)} can be serialized when its tool " +
                        $"is an {nameof(AIFunctionDeclaration)} or one of the hosted tool types in Microsoft.Extensions.AI.Abstractions.");
            }

            writer.WriteEndObject();
        }

        private static string? GetString(JsonElement root, string propertyName) =>
            root.TryGetProperty(propertyName, out JsonElement element) ? element.GetString() : null;

        private static string GetRequiredString(JsonElement root, string propertyName)
        {
            string? value = GetString(root, propertyName);
            if (string.IsNullOrEmpty(value))
            {
                throw new JsonException($"The tool has no '{propertyName}'.");
            }

            return value!;
        }

        private static T? GetValue<T>(JsonElement root, string propertyName, JsonSerializerOptions options)
            where T : class =>
            root.TryGetProperty(propertyName, out JsonElement element) && element.ValueKind != JsonValueKind.Null ?
                (T?)element.Deserialize(GetTypeInfo(typeof(T), options)) :
                null;

        private static void WriteString(Utf8JsonWriter writer, string propertyName, string? value)
        {
            if (value is not null)
            {
                writer.WriteString(propertyName, value);
            }
        }

        private static void WriteValue<T>(Utf8JsonWriter writer, string propertyName, T? value, JsonSerializerOptions options)
            where T : class
        {
            if (value is not null)
            {
                writer.WritePropertyName(propertyName);
                JsonSerializer.Serialize(writer, value, GetTypeInfo(typeof(T), options));
            }
        }

        /// <summary>Gets the type info from <paramref name="options"/>, or from the default options when they don't know the type.</summary>
        private static JsonTypeInfo GetTypeInfo(Type type, JsonSerializerOptions options) =>
            options.TryGetTypeInfo(type, out JsonTypeInfo? typeInfo) ? typeInfo : AIJsonUtilities.DefaultOptions.GetTypeInfo(type);
    }
}
