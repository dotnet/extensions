// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.ML.Tokenizers;
using Xunit;

namespace Microsoft.Extensions.DataIngestion.Chunkers.Tests
{
    public abstract class DocumentTokenChunkerTests : DocumentChunkerTests
    {
        [Fact]
        public async Task SingleChunkText()
        {
            string text = "This is a short document that fits within a single chunk.";
            IngestionDocument doc = new IngestionDocument("singleChunkDoc");
            doc.Sections.Add(new IngestionDocumentSection
            {
                Elements =
                {
                    new IngestionDocumentParagraph(text)
                }
            });

            IngestionChunker<string> chunker = CreateDocumentChunker();
            IReadOnlyList<IngestionChunk<string>> chunks = await chunker.ProcessAsync(doc).ToListAsync();

            IngestionChunk<string> chunk = Assert.Single(chunks);
            Assert.Equal(text, chunk.Content, ignoreLineEndingDifferences: true);
        }

        [Fact]
        public async Task AdjacentElementsAreSeparatedByNewLine()
        {
            IngestionDocument doc = new IngestionDocument("separatedElementsDoc");
            doc.Sections.Add(new IngestionDocumentSection
            {
                Elements =
                {
                    new IngestionDocumentHeader("# Title"),
                    new IngestionDocumentParagraph("Body text."),
                    new IngestionDocumentParagraph("Second paragraph.")
                }
            });

            IngestionChunker<string> chunker = CreateDocumentChunker();
            IReadOnlyList<IngestionChunk<string>> chunks = await chunker.ProcessAsync(doc).ToListAsync();

            IngestionChunk<string> chunk = Assert.Single(chunks);
            Assert.Equal("# Title\nBody text.\nSecond paragraph.", chunk.Content, ignoreLineEndingDifferences: true);
        }

        [Fact]
        public async Task SeparatorsCountTowardsMaxTokensPerChunk()
        {
            const int MaxTokensPerChunk = 20;
            IngestionDocumentSection section = new();
            for (int i = 0; i < 40; i++)
            {
                section.Elements.Add(new IngestionDocumentParagraph("word")); // 1 token
            }

            IngestionDocument doc = new IngestionDocument("manyShortElementsDoc");
            doc.Sections.Add(section);

            IngestionChunker<string> chunker = CreateDocumentChunker(maxTokensPerChunk: MaxTokensPerChunk, overlapTokens: 5);
            IReadOnlyList<IngestionChunk<string>> chunks = await chunker.ProcessAsync(doc).ToListAsync();

            Assert.True(chunks.Count > 1);
            var tokenizer = TiktokenTokenizer.CreateForModel("gpt-4o");
            foreach (IngestionChunk<string> chunk in chunks)
            {
                Assert.InRange(tokenizer.CountTokens(chunk.Content), 1, MaxTokensPerChunk);
                Assert.DoesNotContain("wordword", chunk.Content);
            }
        }
    }
}
