// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Text;
using Microsoft.ML.Tokenizers;
using Microsoft.Shared.Diagnostics;

namespace Microsoft.Extensions.DataIngestion.Chunkers;

#pragma warning disable IDE0058 // Expression value is never used

internal sealed class ElementsChunker
{
    private readonly Tokenizer _tokenizer;
    private readonly int _maxTokensPerChunk;
    private readonly int _newLineTokenCount;
    private readonly StringBuilder _currentChunk;

    internal ElementsChunker(IngestionChunkerOptions options)
    {
        _ = Throw.IfNull(options);

        _tokenizer = options.Tokenizer;
        _maxTokensPerChunk = options.MaxTokensPerChunk;

        // The newline AppendNewLineAndSpan inserts between elements, counted
        // with the chunker's own tokenizer so the count is right for any
        // tokenizer and line ending (#8007).
        _newLineTokenCount = CountTokens(Environment.NewLine.AsSpan());

        // Token count != character count, but StringBuilder will grow as needed.
        _currentChunk = new(capacity: _maxTokensPerChunk);
    }

    // Goals:
    // 1. Create chunks that do not exceed _maxTokensPerChunk when tokenized.
    // 2. Maintain context in each chunk.
    // 3. If a single IngestionDocumentElement exceeds _maxTokensPerChunk, it should be split intelligently (e.g., paragraphs can be split into sentences, tables into rows).
    internal IEnumerable<IngestionChunk<string>> Process(IngestionDocument document, string context, List<IngestionDocumentElement> elements)
    {
        // Not using yield return here as we use ref structs.
        List<IngestionChunk<string>> chunks = [];

        int contextTokenCount = CountTokens(context.AsSpan());
        int totalTokenCount = contextTokenCount;

        // If the context itself exceeds the max tokens per chunk, we can't do anything.
        if (contextTokenCount >= _maxTokensPerChunk)
        {
            ThrowTokenCountExceeded();
        }

        _currentChunk.Append(context);

        for (int elementIndex = 0; elementIndex < elements.Count; elementIndex++)
        {
            IngestionDocumentElement element = elements[elementIndex];
            string? semanticContent = element switch
            {
                // Image exposes:
                // - Markdown: ![Alt Text](url) which is not very useful for embedding.
                // - AlternativeText: usually a short description of the image, can be null or empty. It is usually less than 50 words.
                // - Text: result of OCR, can be longer, but also can be null or empty. It can be several hundred words.
                // We prefer  AlternativeText over Text, as it is usually more relevant.
                IngestionDocumentImage image => image.AlternativeText ?? image.Text,
                _ => element.GetMarkdown()
            };

            if (string.IsNullOrEmpty(semanticContent))
            {
                continue; // An image can come with Markdown, but no AlternativeText or Text.
            }

            int elementTokenCount = CountTokens(semanticContent.AsSpan());

            // AppendNewLineAndSpan puts a newline between the chunk and this
            // element, and that newline costs tokens too (#8007): without it
            // a chunk can come out over the limit by one token per element.
            int separatorTokenCount = SeparatorTokenCount;
            if (elementTokenCount + separatorTokenCount + totalTokenCount <= _maxTokensPerChunk)
            {
                totalTokenCount += elementTokenCount + AppendNewLineAndSpan(_currentChunk, semanticContent.AsSpan());
            }
            else if (element is IngestionDocumentTable table)
            {
                ValueStringBuilder tableBuilder = new(initialCapacity: 8000);

                try
                {
                    AddMarkdownTableRow(table, rowIndex: 0, ref tableBuilder);
                    AddMarkdownTableSeparatorRow(columnCount: table.Cells.GetLength(1), ref tableBuilder);

                    int headerLength = tableBuilder.Length;
                    int headerTokenCount = CountTokens(tableBuilder.AsSpan());

                    // We can't respect the limit if context and header themselves use more tokens.
                    // The header is appended after a newline when the chunk already holds
                    // the context, so that separator counts here too (#8007).
                    int contextSeparatorTokenCount = context.Length > 0 ? _newLineTokenCount : 0;
                    if (contextTokenCount + contextSeparatorTokenCount + headerTokenCount >= _maxTokensPerChunk)
                    {
                        ThrowTokenCountExceeded();
                    }

                    // The header is appended after a newline when the chunk is
                    // non-empty, so the separator counts against the fit too.
                    if (headerTokenCount + SeparatorTokenCount + totalTokenCount >= _maxTokensPerChunk)
                    {
                        // We can't add the header row, so commit what we have accumulated so far.
                        Commit();
                    }

                    totalTokenCount += headerTokenCount;

                    // The separator the table block's append will add, captured
                    // now: nothing touches _currentChunk until that append, and
                    // it is re-captured after any commit below (#8007).
                    int tableSeparatorTokenCount = SeparatorTokenCount;
                    int tableLength = headerLength;

                    int rowCount = table.Cells.GetLength(0);
                    for (int rowIndex = 1; rowIndex < rowCount; rowIndex++)
                    {
                        AddMarkdownTableRow(table, rowIndex, ref tableBuilder);

                        int lastRowTokens = CountTokens(tableBuilder.AsSpan(tableLength));

                        // Appending this row would exceed the limit. The table
                        // block is appended after a newline, so that separator
                        // is reserved here too — the chunk committed below holds
                        // the rows admitted so far plus it (#8007).
                        if (totalTokenCount + lastRowTokens + tableSeparatorTokenCount > _maxTokensPerChunk)
                        {
                            // We append the table as long as it's not just the header.
                            // The separator this append adds was already reserved
                            // by the row-fit check above, so the committed chunk
                            // stays within the limit; Commit() resets the count.
                            if (rowIndex != 1)
                            {
                                AppendNewLineAndSpan(_currentChunk, tableBuilder.AsSpan(0, tableLength - Environment.NewLine.Length));
                            }

                            // And commit the table we built so far.
                            Commit();

                            // Erase previous rows and keep only the header.
                            tableBuilder.Length = headerLength;
                            tableLength = headerLength;
                            totalTokenCount += headerTokenCount;

                            // The builder is the context again now, so the
                            // separator the next append adds may have changed.
                            tableSeparatorTokenCount = SeparatorTokenCount;

                            if (totalTokenCount + lastRowTokens + tableSeparatorTokenCount > _maxTokensPerChunk)
                            {
                                // This row is simply too big even for a fresh chunk:
                                ThrowTokenCountExceeded();
                            }

                            AddMarkdownTableRow(table, rowIndex, ref tableBuilder);
                        }

                        tableLength = tableBuilder.Length;
                        totalTokenCount += lastRowTokens;
                    }

                    totalTokenCount += AppendNewLineAndSpan(_currentChunk, tableBuilder.AsSpan(0, tableLength - Environment.NewLine.Length));
                }
                finally
                {
                    tableBuilder.Dispose();
                }
            }
            else
            {
                ReadOnlySpan<char> remainingContent = semanticContent.AsSpan();

                while (!remainingContent.IsEmpty)
                {
                    // Reserve the newline AppendNewLineAndSpan will put before
                    // this piece: without it the piece fits the budget but the
                    // chunk it lands in does not (#8007).
                    int splitSeparatorTokenCount = SeparatorTokenCount;
                    int budget = _maxTokensPerChunk - totalTokenCount - splitSeparatorTokenCount;
                    if (budget <= 0)
                    {
                        if (totalTokenCount == contextTokenCount)
                        {
                            // The context plus the separator already fill the
                            // chunk: not even one token of content fits.
                            ThrowTokenCountExceeded();
                        }

                        // The reserved separator alone fills this chunk, so
                        // there is no room for a piece of this element: commit
                        // and retry it in a fresh chunk (#8007).
                        Commit();
                        continue;
                    }

                    int index = _tokenizer.GetIndexByTokenCount(
                        text: remainingContent,
                        maxTokenCount: budget,
                        out string? normalizedText,
                        out int tokenCount,
                        considerNormalization: false); // We don't normalize, just append as-is to keep original content.

                    // some tokens fit
                    if (index > 0)
                    {
                        // We could try to split by sentences or other delimiters, but it's complicated.
                        // For simplicity, we will just split at the last new line that fits.
                        // Our promise is not to go over the max token count, not to create perfect chunks.
                        int newLineIndex = remainingContent.Slice(0, index).LastIndexOf('\n');
                        if (newLineIndex > 0)
                        {
                            index = newLineIndex + 1; // We want to include the new line character (works for "\r\n" as well).
                            tokenCount = CountTokens(remainingContent.Slice(0, index));
                        }

                        totalTokenCount += tokenCount;
                        ReadOnlySpan<char> spanToAppend = remainingContent.Slice(0, index);
                        totalTokenCount += AppendNewLineAndSpan(_currentChunk, spanToAppend);
                        remainingContent = remainingContent.Slice(index);
                    }
                    else if (totalTokenCount == contextTokenCount)
                    {
                        // We are at the beginning of a chunk, and even a single token does not fit.
                        ThrowTokenCountExceeded();
                    }

                    if (!remainingContent.IsEmpty)
                    {
                        Commit();
                    }
                }
            }

            if (totalTokenCount == _maxTokensPerChunk)
            {
                Commit();
            }
        }

        if (totalTokenCount > contextTokenCount)
        {
            chunks.Add(new(_currentChunk.ToString(), document, context));
        }

        _currentChunk.Clear();

        return chunks;

        void Commit()
        {
            chunks.Add(new(_currentChunk.ToString(), document, context));

            // We keep the context in the current chunk as it's the same for all elements.
            _currentChunk.Remove(
                startIndex: context.Length,
                length: _currentChunk.Length - context.Length);
            totalTokenCount = contextTokenCount;
        }

        static void ThrowTokenCountExceeded()
            => throw new InvalidOperationException("Can't fit in the current chunk. Consider increasing max tokens per chunk.");
    }

    // Tokens the next AppendNewLineAndSpan call on _currentChunk is about to
    // add before its content: one newline when the chunk already holds text,
    // none for an empty chunk. Read it before appending — the append reports
    // the same number as its return value, and the two must stay in step.
    private int SeparatorTokenCount => _currentChunk.Length > 0 ? _newLineTokenCount : 0;

    private static void AddMarkdownTableRow(IngestionDocumentTable table, int rowIndex, ref ValueStringBuilder vsb)
    {
        for (int columnIndex = 0; columnIndex < table.Cells.GetLength(1); columnIndex++)
        {
            vsb.Append('|');
            vsb.Append(' ');
            string? cellContent = table.Cells[rowIndex, columnIndex] switch
            {
                null => null,
                IngestionDocumentImage img => img.AlternativeText ?? img.Text,
                IngestionDocumentElement other => other.GetMarkdown()
            };
            vsb.Append(cellContent);
            vsb.Append(' ');
        }

        vsb.Append('|');
        vsb.Append(Environment.NewLine);
    }

    private static void AddMarkdownTableSeparatorRow(int columnCount, ref ValueStringBuilder vsb)
    {
        const int DashCount = 3; // The dash count does not need to match the header length.
        for (int columnIndex = 0; columnIndex < columnCount; columnIndex++)
        {
            vsb.Append('|');
            vsb.Append(' ');
            vsb.Append('-', DashCount);
            vsb.Append(' ');
        }

        vsb.Append('|');
        vsb.Append(Environment.NewLine);
    }

    // Appends chars after a newline when the builder already holds text.
    // Returns the tokens the newline added (0 when the chunk was empty and
    // no newline was added), so callers can keep the running token count
    // equal to what the chunk actually holds (#8007).
    private int AppendNewLineAndSpan(StringBuilder stringBuilder, ReadOnlySpan<char> chars)
    {
        int separatorTokenCount = 0;

        // Don't start an empty chunk (no context provided) with a new line.
        if (stringBuilder.Length > 0)
        {
            stringBuilder.AppendLine();
            separatorTokenCount = _newLineTokenCount;
        }

#if NET
        stringBuilder.Append(chars);
#else
        stringBuilder.Append(chars.ToString());
#endif

        return separatorTokenCount;
    }

    private int CountTokens(ReadOnlySpan<char> input)
        => _tokenizer.CountTokens(input, considerNormalization: false);
}
