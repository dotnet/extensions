// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.Extensions.VectorData;
using VectorData.ConformanceTests.Support;
using Xunit;

namespace VectorData.ConformanceTests;

public abstract class DistanceFunctionTests<TKey>(DistanceFunctionTests<TKey>.Fixture fixture)
    where TKey : notnull
{
    [Fact]
    public virtual Task CosineDistance()
        => Test(DistanceFunction.CosineDistance, 0, 2, 1, [0, 2, 1]);

    [Fact]
    public virtual Task CosineSimilarity()
        => Test(DistanceFunction.CosineSimilarity, 1, -1, 0, [0, 2, 1]);

    [Fact]
    public virtual Task DotProductSimilarity()
        => Test(DistanceFunction.DotProductSimilarity, 1, -1, 0, [0, 2, 1]);

    [Fact]
    public virtual Task NegativeDotProductSimilarity()
        => Test(DistanceFunction.NegativeDotProductSimilarity, -1, 1, 0, [0, 2, 1]);

    [Fact]
    public virtual Task EuclideanDistance()
        => Test(DistanceFunction.EuclideanDistance, 0, 2, 1.73, [0, 2, 1]);

    [Fact]
    public virtual Task EuclideanSquaredDistance()
        => Test(DistanceFunction.EuclideanSquaredDistance, 0, 4, 3, [0, 2, 1]);

    [Fact]
    public virtual Task HammingDistance()
        => Test(DistanceFunction.HammingDistance, 0, 1, 3, [0, 1, 2]);

    [Fact]
    public virtual Task ManhattanDistance()
        => Test(DistanceFunction.ManhattanDistance, 0, 2, 3, [0, 1, 2]);

    [Fact]
    public virtual Task ScoreThreshold_with_non_invariant_culture()
        => TestCulture.RunAsync(async () =>
        {
            using var collection = fixture.CreateCollection(fixture.TestStore.DefaultDistanceFunction);
            await collection.EnsureCollectionDeletedAsync();
            await collection.EnsureCollectionExistsAsync();

            // TestScoreThreshold uses the score of the second result as the threshold,
            // so the second vector is chosen to have a fractional score.
            List<SearchRecord> records =
            [
                new() { Key = fixture.GenerateNextKey<TKey>(), Int = 1, Vector = new([1, 0, 0, 0]) },
                new() { Key = fixture.GenerateNextKey<TKey>(), Int = 2, Vector = new([0.25f, 0.5f, 0, 0]) },
                new() { Key = fixture.GenerateNextKey<TKey>(), Int = 3, Vector = new([-1, 0, 0, 0]) }
            ];

            await collection.UpsertAsync(records);
            await fixture.TestStore.WaitForDataAsync(collection, records.Count, vectorSize: 4);

            await TestScoreThreshold(collection);
        });

    protected virtual async Task Test(
        string distanceFunction,
        double expectedExactMatchScore,
        double expectedOppositeScore,
        double expectedOrthogonalScore,
        int[] resultOrder)
    {
        using var collection = fixture.CreateCollection(distanceFunction);
        await collection.EnsureCollectionDeletedAsync();
        await collection.EnsureCollectionExistsAsync();

        ReadOnlyMemory<float> baseVector = new([1, 0, 0, 0]);
        ReadOnlyMemory<float> oppositeVector = new([-1, 0, 0, 0]);
        ReadOnlyMemory<float> orthogonalVector = new([0f, -1f, -1f, 0f]);

        double[] scoreDictionary =
        [
            expectedExactMatchScore,
            expectedOppositeScore,
            expectedOrthogonalScore
        ];

        double[] expectedScores =
        [
            scoreDictionary[resultOrder[0]],
            scoreDictionary[resultOrder[1]],
            scoreDictionary[resultOrder[2]]
        ];

        List<SearchRecord> insertedRecords =
        [
            new()
            {
                Key = fixture.GenerateNextKey<TKey>(),
                Int = 1,
                Vector = baseVector,
            },
            new()
            {
                Key = fixture.GenerateNextKey<TKey>(),
                Int = 2,
                Vector = oppositeVector,
            },
            new()
            {
                Key = fixture.GenerateNextKey<TKey>(),
                Int = 3,
                Vector = orthogonalVector,
            }
        ];
        SearchRecord[] expectedRecords =
        [
            insertedRecords[resultOrder[0]],
            insertedRecords[resultOrder[1]],
            insertedRecords[resultOrder[2]]
        ];

        await collection.UpsertAsync(insertedRecords);

        await fixture.TestStore.WaitForDataAsync(collection, insertedRecords.Count, vectorSize: 4);

        var results = await collection.SearchAsync(baseVector, top: 3).ToListAsync();

        Assert.Equal(expectedRecords.Length, results.Count);
        for (int i = 0; i < results.Count; i++)
        {
            Assert.Equal(expectedRecords[i].Key, results[i].Record.Key);
            Assert.Equal(expectedRecords[i].Int, results[i].Record.Int);
            if (fixture.AssertScores)
            {
                Assert.Equal(Math.Round(expectedScores[i], 2), Math.Round(results[i].Score!.Value, 2));
            }
        }

        await TestScoreThreshold(collection);
    }

    protected virtual async Task TestScoreThreshold(VectorStoreCollection<TKey, SearchRecord> collection)
    {
        if (!fixture.TestStore.SupportsScoreThreshold)
        {
            await Assert.ThrowsAsync<NotSupportedException>(async () =>
            {
                await collection
                    .SearchAsync(
                        new ReadOnlyMemory<float>([1, 0, 0, 0]),
                        top: 3,
                        new() { ScoreThreshold = 0.9 })
                    .ToListAsync();
            });

            return;
        }

        // Fetch the top three records, then use the second's returned score as the threshold.
        var results = await collection
            .SearchAsync(new ReadOnlyMemory<float>([1, 0, 0, 0]), top: 3)
            .ToListAsync();

        var threshold = results[1].Score;

        var filteredResults = await collection
            .SearchAsync(
                new ReadOnlyMemory<float>([1, 0, 0, 0]),
                top: 3,
                new() { ScoreThreshold = threshold })
            .ToListAsync();

        // Some providers use inclusive thresholds (>=), returning 2 results (first and second),
        // while others use exclusive thresholds (>), returning only 1 result (first).
        Assert.True(filteredResults.Count is 1 or 2);
        Assert.Equal(results[0].Record.Key, filteredResults[0].Record.Key);
        if (filteredResults.Count == 2)
        {
            Assert.Equal(results[1].Record.Key, filteredResults[1].Record.Key);
        }
    }

    public abstract class Fixture : VectorStoreFixture
    {
        protected virtual string CollectionNameBase => nameof(DistanceFunctionTests<int>);
        public virtual string CollectionName => TestStore.AdjustCollectionName(CollectionNameBase);

        protected virtual string? IndexKind => null;

        public virtual bool AssertScores { get; } = true;

        public virtual VectorStoreCollection<TKey, SearchRecord> CreateCollection(string distanceFunction)
        {
            VectorStoreCollectionDefinition definition = new()
            {
                Properties =
                [
                    new VectorStoreKeyProperty(nameof(SearchRecord.Key), typeof(TKey)),
                    new VectorStoreDataProperty(nameof(SearchRecord.Int), typeof(int)),
                    new VectorStoreVectorProperty(nameof(SearchRecord.Vector), typeof(ReadOnlyMemory<float>), dimensions: 4)
                    {
                        DistanceFunction = distanceFunction,
                        IndexKind = IndexKind ?? DefaultIndexKind
                    }
                ]
            };

            return TestStore.CreateCollection<TKey, SearchRecord>(CollectionName, definition);
        }
    }

    public class SearchRecord
    {
        public TKey Key { get; set; } = default!;
        public int Int { get; set; }
        public ReadOnlyMemory<float> Vector { get; set; }
    }
}
