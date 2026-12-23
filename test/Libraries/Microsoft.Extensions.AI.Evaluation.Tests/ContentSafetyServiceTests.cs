// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

extern alias Evaluation;
using System.Globalization;
using Evaluation::Microsoft.Extensions.AI.Evaluation;
using Microsoft.Extensions.AI.Evaluation.Safety;
using Xunit;

namespace Microsoft.Extensions.AI.Evaluation.Tests;

public class ContentSafetyServiceTests
{
    [Theory]
    [InlineData("en-US")]
    [InlineData("de-DE")]
    [InlineData("fr-FR")]
    public void StringLabelIsParsedIndependentlyOfTheCurrentCulture(string cultureName)
    {
        const string AnnotationResponse = """[{ "violence": "{\"label\":\"2.5\",\"reasoning\":\"reason\"}" }]""";

        CultureInfo originalCulture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo(cultureName);

        try
        {
            EvaluationResult result = ContentSafetyService.ParseAnnotationResult(AnnotationResponse);

            NumericMetric metric = Assert.IsType<NumericMetric>(result.Metrics["violence"]);
            Assert.Equal(2.5, metric.Value);
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
        }
    }
}
