// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

#pragma warning disable CA1307 // Specify StringComparison for clarity
#pragma warning disable CA1308 // Normalize strings to uppercase

namespace Microsoft.Extensions.AI;

/// <summary>Shared helpers for serializing chat messages to the OpenTelemetry gen-ai message-parts shape.</summary>
internal static class OtelMessageSerializer
{
    /// <summary>
    /// The maximum depth at which nested tool-output contents are projected into OTel parts.
    /// Contents nested deeper than this use the empty-object fallback instead.
    /// </summary>
    private const int MaxNestedContentDepth = 3;

    internal static readonly JsonSerializerOptions DefaultOptions = CreateDefaultOptions();

    private static readonly JsonElement _emptyObject =
        JsonSerializer.SerializeToElement(new object(), DefaultOptions.GetTypeInfo(typeof(object)));

    private static JsonSerializerOptions CreateDefaultOptions()
    {
        JsonSerializerOptions options = new(OtelContext.Default.Options)
        {
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        options.TypeInfoResolverChain.Add(AIJsonUtilities.DefaultOptions.TypeInfoResolver!);
        options.MakeReadOnly();

        return options;
    }

    internal static string SerializeChatMessages(
        IEnumerable<ChatMessage> messages, ChatFinishReason? chatFinishReason = null, JsonSerializerOptions? customContentSerializerOptions = null)
    {
        List<object> output = [];

        string? finishReason =
            chatFinishReason?.Value is null ? null :
            chatFinishReason == ChatFinishReason.Length ? "length" :
            chatFinishReason == ChatFinishReason.ContentFilter ? "content_filter" :
            chatFinishReason == ChatFinishReason.ToolCalls ? "tool_call" :
            "stop";

        foreach (ChatMessage message in messages)
        {
            OtelMessage m = new()
            {
                FinishReason = finishReason,
                Role =
                    message.Role == ChatRole.Assistant ? "assistant" :
                    message.Role == ChatRole.Tool ? "tool" :
                    message.Role == ChatRole.System || message.Role == new ChatRole("developer") ? "system" :
                    "user",
                Name = message.AuthorName,
            };

            foreach (AIContent content in message.Contents)
            {
                if (MapContentToPart(content, customContentSerializerOptions) is { } part)
                {
                    m.Parts.Add(part);
                }
            }

            output.Add(m);
        }

        return JsonSerializer.Serialize(output, DefaultOptions.GetTypeInfo(typeof(IList<object>)));
    }

    /// <summary>Maps a single <see cref="AIContent"/> to its OpenTelemetry part shape, or <see langword="null"/> to skip it.</summary>
    /// <remarks>
    /// This is the single mapping used by both the chat and realtime OTel clients, so their part shapes stay aligned.
    /// Tool-result outputs are projected through the same mapping (see <see cref="ProjectNestedContents"/>),
    /// so nested reasoning never records protected data and nested contents are never serialized as whole
    /// <see cref="AIContent"/> objects.
    /// </remarks>
    internal static object? MapContentToPart(
        AIContent? content,
        JsonSerializerOptions? customContentSerializerOptions,
        JsonSerializerOptions? fallbackOptions = null,
        int depth = 0)
    {
        if (content is null)
        {
            return null;
        }

        if (depth > MaxNestedContentDepth)
        {
            // Too deeply nested to project; use the same empty-object fallback as unknown built-in content.
            return new OtelGenericPart { Type = content.GetType().FullName!, Content = _emptyObject };
        }

        switch (content)
        {
            // These are all specified in the convention:

            case TextContent tc:
                return new OtelGenericPart { Content = tc.Text };

            case TextReasoningContent trc:
                return new OtelGenericPart { Type = "reasoning", Content = trc.Text };

            case FunctionCallContent fcc:
                return new OtelToolCallRequestPart
                {
                    Id = fcc.CallId,
                    Name = fcc.Name,
                    Arguments = fcc.Arguments,
                };

            case FunctionResultContent frc:
                return new OtelToolCallResponsePart
                {
                    Id = frc.CallId,
                    Response = frc.Result,
                };

            case DataContent dc:
                return new OtelBlobPart
                {
                    Content = dc.Base64Data.ToString(),
                    MimeType = dc.MediaType,
                    Modality = DeriveModalityFromMediaType(dc.MediaType),
                };

            case UriContent uc:
                return new OtelUriPart
                {
                    Uri = uc.Uri.IsAbsoluteUri ? uc.Uri.AbsoluteUri : uc.Uri.OriginalString,
                    MimeType = uc.MediaType,
                    Modality = DeriveModalityFromMediaType(uc.MediaType),
                };

            case HostedFileContent fc:
                return new OtelFilePart
                {
                    FileId = fc.FileId,
                    MimeType = fc.MediaType,
                    Modality = DeriveModalityFromMediaType(fc.MediaType),
                };

            // These are non-standard and are using the "generic" non-text part that provides an extensibility mechanism:

            case HostedVectorStoreContent vsc:
                return new OtelGenericPart { Type = "vector_store", Content = vsc.VectorStoreId };

            case ErrorContent ec:
                return new OtelGenericPart { Type = "error", Content = ec.Message };

            // Server tool call content types as specified in the OpenTelemetry semantic conventions:

            case WebSearchToolCallContent wstcc:
                return new OtelServerToolCallPart<OtelWebSearchToolCall>
                {
                    Id = wstcc.CallId,
                    Name = "web_search",
                    ServerToolCall = new OtelWebSearchToolCall
                    {
                        Queries = wstcc.Queries,
                    },
                };

            case WebSearchToolResultContent wstrc:
                return new OtelServerToolCallResponsePart<OtelWebSearchToolCallResponse>
                {
                    Id = wstrc.CallId,
                    ServerToolCallResponse = new OtelWebSearchToolCallResponse
                    {
                        Output = ProjectNestedContents(wstrc.Outputs, customContentSerializerOptions, fallbackOptions, depth + 1),
                    },
                };

            case CodeInterpreterToolCallContent citcc:
                return new OtelServerToolCallPart<OtelCodeInterpreterToolCall>
                {
                    Id = citcc.CallId,
                    Name = "code_interpreter",
                    ServerToolCall = new OtelCodeInterpreterToolCall
                    {
                        Code = ExtractCodeFromInputs(citcc.Inputs),
                    },
                };

            case CodeInterpreterToolResultContent citrc:
                return new OtelServerToolCallResponsePart<OtelCodeInterpreterToolCallResponse>
                {
                    Id = citrc.CallId,
                    ServerToolCallResponse = new OtelCodeInterpreterToolCallResponse
                    {
                        Output = ProjectNestedContents(citrc.Outputs, customContentSerializerOptions, fallbackOptions, depth + 1),
                    },
                };

            case ImageGenerationToolCallContent igtcc:
                return new OtelServerToolCallPart<OtelImageGenerationToolCall>
                {
                    Id = igtcc.CallId,
                    Name = "image_generation",
                    ServerToolCall = new OtelImageGenerationToolCall(),
                };

            case ImageGenerationToolResultContent igtrc:
                return new OtelServerToolCallResponsePart<OtelImageGenerationToolCallResponse>
                {
                    Id = igtrc.CallId,
                    ServerToolCallResponse = new OtelImageGenerationToolCallResponse
                    {
                        Output = ProjectNestedContents(igtrc.Outputs, customContentSerializerOptions, fallbackOptions, depth + 1),
                    },
                };

            case McpServerToolCallContent mstcc:
                return new OtelServerToolCallPart<OtelMcpToolCall>
                {
                    Id = mstcc.CallId,
                    Name = mstcc.Name,
                    ServerToolCall = new OtelMcpToolCall
                    {
                        Arguments = mstcc.Arguments as IReadOnlyDictionary<string, object?> ?? mstcc.Arguments?.ToDictionary(k => k.Key, v => v.Value),
                        ServerName = mstcc.ServerName,
                    },
                };

            case McpServerToolResultContent mstrc:
                return new OtelServerToolCallResponsePart<OtelMcpToolCallResponse>
                {
                    Id = mstrc.CallId,
                    ServerToolCallResponse = new OtelMcpToolCallResponse
                    {
                        Output = ProjectNestedContents(mstrc.Outputs, customContentSerializerOptions, fallbackOptions, depth + 1),
                    },
                };

            case ToolApprovalRequestContent fareqc when fareqc.ToolCall is McpServerToolCallContent mcpToolCall:
                return new OtelServerToolCallPart<OtelMcpApprovalRequest>
                {
                    Id = fareqc.RequestId,
                    Name = mcpToolCall.Name,
                    ServerToolCall = new OtelMcpApprovalRequest
                    {
                        Arguments = mcpToolCall.Arguments,
                        ServerName = mcpToolCall.ServerName,
                    },
                };

            case ToolApprovalResponseContent farespc when farespc.ToolCall is McpServerToolCallContent:
                return new OtelServerToolCallResponsePart<OtelMcpApprovalResponse>
                {
                    Id = farespc.RequestId,
                    ServerToolCallResponse = new OtelMcpApprovalResponse
                    {
                        Approved = farespc.Approved,
                    },
                };

            default:
                JsonElement element = SerializeUnknownContent(content, customContentSerializerOptions, fallbackOptions);
                return new OtelGenericPart
                {
                    Type = content.GetType().FullName!,
                    Content = element.ValueKind != JsonValueKind.Undefined ? element : _emptyObject,
                };
        }
    }

    /// <summary>Projects nested tool-output contents through the same part mapping used for top-level content.</summary>
    /// <remarks>
    /// Serializing outputs as whole <see cref="AIContent"/> objects would record nested reasoning's
    /// protected data, and can fail in realtime, whose serializer has no metadata for <c>List&lt;AIContent&gt;</c>.
    /// </remarks>
    internal static List<object>? ProjectNestedContents(
        IList<AIContent>? contents,
        JsonSerializerOptions? customContentSerializerOptions,
        JsonSerializerOptions? fallbackOptions = null,
        int depth = 0)
    {
        if (contents is null)
        {
            return null;
        }

        List<object> parts = [];
        foreach (AIContent? content in contents)
        {
            if (MapContentToPart(content, customContentSerializerOptions, fallbackOptions, depth) is { } part)
            {
                parts.Add(part);
            }
        }

        return parts;
    }

    /// <summary>Serializes custom content without falling back to whole-object serialization for built-in content.</summary>
    internal static JsonElement SerializeUnknownContent(
        AIContent? content, JsonSerializerOptions? customContentSerializerOptions, JsonSerializerOptions? fallbackOptions = null)
    {
        if (content is null)
        {
            return default;
        }

        // Built-in content may contain provider-only data and must use an explicit telemetry projection.
        if (content.GetType().Assembly == typeof(AIContent).Assembly)
        {
            return _emptyObject;
        }

        try
        {
            JsonSerializerOptions fallback = fallbackOptions ?? DefaultOptions;
            JsonTypeInfo? unknownContentTypeInfo =
                customContentSerializerOptions?.TryGetTypeInfo(content.GetType(), out JsonTypeInfo? ctsi) is true ? ctsi :
                fallback.TryGetTypeInfo(content.GetType(), out JsonTypeInfo? dtsi) ? dtsi :
                null;

            if (unknownContentTypeInfo is not null)
            {
                return JsonSerializer.SerializeToElement(content, unknownContentTypeInfo);
            }
        }
        catch
        {
            // Ignore the contents of any parts that can't be serialized.
        }

        return default;
    }

    /// <summary>Derives the OTel <c>modality</c> classifier from a media type's top-level type.</summary>
    /// <remarks>
    /// The modality is required by the OTel schema, so an empty string is returned when a modality cannot be derived.
    /// </remarks>
    internal static string DeriveModalityFromMediaType(string? mediaType)
    {
        if (mediaType is not null)
        {
            int pos = mediaType.IndexOf('/');
            if (pos > 0)
            {
                ReadOnlySpan<char> topLevel = mediaType.AsSpan(0, pos).Trim();
                if (!topLevel.IsEmpty)
                {
                    return topLevel.ToString().ToLowerInvariant();
                }
            }
        }

        return string.Empty;
    }

    /// <summary>Extracts code text from code interpreter inputs.</summary>
    /// <remarks>
    /// Code interpreter inputs typically contain a DataContent with a "text/x-python" or similar
    /// media type representing the code to execute.
    /// </remarks>
    private static string? ExtractCodeFromInputs(IList<AIContent>? inputs)
    {
        if (inputs is not null)
        {
            foreach (var input in inputs)
            {
                // Check for DataContent with text MIME types
                if (input is DataContent dc && dc.HasTopLevelMediaType("text"))
                {
                    // Return the data as a string (decode bytes as UTF8)
                    return Encoding.UTF8.GetString(dc.Data.ToArray());
                }

                // Check for TextContent
                if (input is TextContent tc && !string.IsNullOrEmpty(tc.Text))
                {
                    return tc.Text;
                }
            }
        }

        return null;
    }
}
