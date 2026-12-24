// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Linq;

#pragma warning disable MEAI001 // Type is for evaluation purposes only and is subject to change or removal in future updates.

namespace Microsoft.Extensions.AI;

/// <summary>Applies <see cref="ToolAdditionContent"/> and <see cref="ToolRemovalContent"/> in a chat history to the tools sent with a request.</summary>
internal static class ToolChanges
{
    /// <summary>
    /// For a provider that accepts function declarations at their position in the conversation, and no other tool change:
    /// removes from <see cref="ChatOptions.Tools"/> every function whose first change in <paramref name="messages"/> is a
    /// <see cref="ToolAdditionContent"/>, since the history introduces those functions where they were added, and applies
    /// the changes to other tools to <see cref="ChatOptions.Tools"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A tool that isn't a function and whose last change is a removal is left out of the tools. One whose last change is an
    /// addition is kept, or added from the content when <see cref="ChatOptions.Tools"/> doesn't have a tool that isn't a function
    /// under that name. A removal isn't applied to a function: the provider has no form for it, and the caller decides whether
    /// the function stays in <see cref="ChatOptions.Tools"/>.
    /// </para>
    /// <para>
    /// <paramref name="messages"/> is replaced with a list when it has to be scanned, so that the caller can enumerate it again.
    /// </para>
    /// </remarks>
    /// <returns><paramref name="options"/> itself when the tools don't change; otherwise a clone with the tools to declare up front.</returns>
    public static ChatOptions? WithFunctionsIntroducedInHistory(ref IEnumerable<ChatMessage> messages, ChatOptions? options)
    {
        messages = AsList(messages);

        // The functions whose first change is an addition, and the last change to each tool that isn't a function.
        // A removal names a tool of either kind, so it counts for both.
        HashSet<string>? seen = null;
        HashSet<string>? introduced = null;
        Dictionary<string, AITool?>? finalState = null;
        foreach (ChatMessage message in messages)
        {
            foreach (AIContent content in message.Contents)
            {
                switch (content)
                {
                    case ToolAdditionContent { Tool: AIFunctionDeclaration function }:
                        if ((seen ??= new(StringComparer.Ordinal)).Add(function.Name))
                        {
                            _ = (introduced ??= new(StringComparer.Ordinal)).Add(function.Name);
                        }

                        break;

                    case ToolAdditionContent addition:
                        (finalState ??= new(StringComparer.Ordinal))[GetName(addition.Tool)] = addition.Tool;
                        break;

                    case ToolRemovalContent removal:
                        _ = (seen ??= new(StringComparer.Ordinal)).Add(removal.ToolName);
                        (finalState ??= new(StringComparer.Ordinal))[removal.ToolName] = null;
                        break;
                }
            }
        }

        if (introduced is null && finalState is null)
        {
            return options;
        }

        bool changed = false;
        List<AITool> tools = [];
        HashSet<string>? present = null;
        foreach (AITool tool in options?.Tools ?? [])
        {
            if (tool is AIFunctionDeclaration)
            {
                if (introduced?.Contains(tool.Name) is true)
                {
                    changed = true;
                    continue;
                }
            }
            else
            {
                string key = GetName(tool);
                if (finalState is not null && finalState.TryGetValue(key, out AITool? state) && state is null)
                {
                    changed = true;
                    continue;
                }

                _ = (present ??= new(StringComparer.Ordinal)).Add(key);
            }

            tools.Add(tool);
        }

        if (finalState is not null)
        {
            foreach (KeyValuePair<string, AITool?> entry in finalState)
            {
                if (entry.Value is { } added && (present ??= new(StringComparer.Ordinal)).Add(entry.Key))
                {
                    tools.Add(added);
                    changed = true;
                }
            }
        }

        if (!changed)
        {
            return options;
        }

        options = options?.Clone() ?? new();
        options.Tools = tools;
        return options;
    }

    /// <summary>
    /// For a provider with no form for tool changes at a position in the conversation: applies the changes in
    /// <paramref name="messages"/> to <see cref="ChatOptions.Tools"/> and removes them from the history.
    /// </summary>
    /// <remarks>
    /// A tool whose last change is a removal is left out of the tools. A tool whose last change is an addition is kept, or added
    /// from the content when <see cref="ChatOptions.Tools"/> doesn't have a tool of that name. A message that held only tool
    /// changes is left out of the history. <paramref name="messages"/> is replaced with a list, so that the caller can enumerate
    /// it again.
    /// </remarks>
    /// <exception cref="InvalidOperationException">
    /// <see cref="ChatOptions.ToolMode"/> requires a function whose last change in <paramref name="messages"/> is a removal.
    /// </exception>
    public static void ApplyToTools(ref IEnumerable<ChatMessage> messages, ref ChatOptions? options)
    {
        messages = AsList(messages);

        // The last change to each tool. A function and a tool of another kind can share a name, so the kind is part of the key.
        // A removal names a tool of either kind, so it counts for both.
        Dictionary<(bool IsFunction, string Name), AITool?>? finalState = null;
        foreach (ChatMessage message in messages)
        {
            foreach (AIContent content in message.Contents)
            {
                switch (content)
                {
                    case ToolAdditionContent addition:
                        (finalState ??= [])[GetKey(addition.Tool)] = addition.Tool;
                        break;

                    case ToolRemovalContent removal:
                        finalState ??= [];
                        finalState[(true, removal.ToolName)] = null;
                        finalState[(false, removal.ToolName)] = null;
                        break;
                }
            }
        }

        if (finalState is null)
        {
            return;
        }

        if (options?.ToolMode is RequiredChatToolMode { RequiredFunctionName: { } requiredName } &&
            finalState.TryGetValue((true, requiredName), out AITool? requiredState) && requiredState is null)
        {
            throw new InvalidOperationException(
                $"The tool mode requires the function '{requiredName}', but a {nameof(ToolRemovalContent)} in the history removes it.");
        }

        List<AITool> tools = [];
        HashSet<(bool IsFunction, string Name)> present = [];
        foreach (AITool tool in options?.Tools ?? [])
        {
            (bool IsFunction, string Name) key = GetKey(tool);
            if (!finalState.TryGetValue(key, out AITool? state) || state is not null)
            {
                tools.Add(tool);
                _ = present.Add(key);
            }
        }

        foreach (KeyValuePair<(bool IsFunction, string Name), AITool?> entry in finalState)
        {
            if (entry.Value is { } added && present.Add(entry.Key))
            {
                tools.Add(added);
            }
        }

        options = options?.Clone() ?? new();
        options.Tools = tools;

        List<ChatMessage> stripped = [];
        foreach (ChatMessage message in messages)
        {
            if (!message.Contents.Any(static c => c is ToolAdditionContent or ToolRemovalContent))
            {
                stripped.Add(message);
                continue;
            }

            List<AIContent> remaining = [.. message.Contents.Where(static c => c is not (ToolAdditionContent or ToolRemovalContent))];
            if (remaining.Count > 0)
            {
                ChatMessage clone = message.Clone();
                clone.Contents = remaining;
                stripped.Add(clone);
            }
        }

        messages = stripped;
    }

    /// <summary>
    /// Gets the name that identifies <paramref name="tool"/> in tool changes: the server name for a hosted MCP server, which is
    /// also how <see cref="HostedToolSearchTool.DeferredTools"/> names one, and the tool's name otherwise.
    /// </summary>
    private static string GetName(AITool tool) =>
        tool is HostedMcpServerTool mcpServerTool ? mcpServerTool.ServerName : tool.Name;

    /// <summary>Gets the kind and name that identify <paramref name="tool"/> in tool changes.</summary>
    private static (bool IsFunction, string Name) GetKey(AITool tool) =>
        (tool is AIFunctionDeclaration, GetName(tool));

    /// <summary>Gets <paramref name="messages"/> as a list, so that a sequence that can only be enumerated once is enumerated once.</summary>
    private static IList<ChatMessage> AsList(IEnumerable<ChatMessage> messages) =>
        messages as IList<ChatMessage> ?? [.. messages];
}
