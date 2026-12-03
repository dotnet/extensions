// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Text;
using Microsoft.Extensions.AI;

namespace Microsoft.Extensions.Documents;

/// <summary>Reads plain text from structured documents for the <c>GetText</c> methods.</summary>
internal static class ExtractionDocumentText
{
    public static string Read(ExtractionDocument document)
    {
        StringBuilder builder = new();
        Walker walker = new(builder);
        AppendPayload(builder, document.Content);
        foreach (ExtractionDocumentSection section in document.Sections)
        {
            if (section is null)
            {
                throw new InvalidOperationException("A document cannot traverse a null section.");
            }

            walker.Append(section);
        }

        return builder.ToString();
    }

    public static string Read(ExtractionDocumentElement? element)
    {
        if (element is null)
        {
            return string.Empty;
        }

        StringBuilder builder = new();
        new Walker(builder).Append(element);
        return builder.ToString();
    }

    private static void AppendPayload(StringBuilder builder, AIContent? content)
    {
        if (content is TextContent text)
        {
            AppendText(builder, text.Text);
        }
    }

    private static void AppendText(StringBuilder builder, string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        // A fixed separator keeps the text, its offsets and any hashes of it identical on every platform.
        if (builder.Length > 0)
        {
            _ = builder.Append('\n');
        }

        _ = builder.Append(text);
    }

    /// <summary>Reads a hierarchy in pre-order with an explicit stack, so nesting depth is bounded only by memory.</summary>
    private sealed class Walker(StringBuilder builder)
    {
        private readonly HashSet<ExtractionDocumentElement> _path = [];
        private readonly Stack<(ExtractionDocumentElement Container, IEnumerator<ExtractionDocumentElement> Children)> _stack = new();

        public void Append(ExtractionDocumentElement root)
        {
            Visit(root);
            while (_stack.Count > 0)
            {
                (ExtractionDocumentElement container, IEnumerator<ExtractionDocumentElement> children) = _stack.Peek();
                if (children.MoveNext())
                {
                    Visit(children.Current);
                }
                else
                {
                    _ = _stack.Pop();
                    _ = _path.Remove(container);
                }
            }
        }

        private static IEnumerator<ExtractionDocumentElement> EnumerateChildren(ExtractionDocumentSection section)
        {
            foreach (ExtractionDocumentElement child in section.Elements)
            {
                yield return child ?? throw new InvalidOperationException("A document cannot traverse a null element.");
            }
        }

        private static IEnumerator<ExtractionDocumentElement> EnumerateChildren(ExtractionDocumentTableElement table)
        {
            foreach (ExtractionDocumentTableCell cell in table.Cells)
            {
                if (cell.Content is { } content)
                {
                    yield return content;
                }
            }
        }

        private void Visit(ExtractionDocumentElement element)
        {
            AppendPayload(builder, element.Content);
            AppendText(builder, element.ReadAdditionalText());

            IEnumerator<ExtractionDocumentElement>? children = element switch
            {
                ExtractionDocumentSection section => EnumerateChildren(section),
                ExtractionDocumentTableElement table => EnumerateChildren(table),
                _ => null,
            };

            if (children is not null)
            {
                if (!_path.Add(element))
                {
                    throw new InvalidOperationException("A document cannot traverse a cyclic section or table relationship.");
                }

                _stack.Push((element, children));
            }
        }
    }
}
