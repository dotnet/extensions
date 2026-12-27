// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;

namespace VectorData.ConformanceTests.Support;

/// <summary>
/// Runs tests under a culture that formats numbers differently from the invariant culture.
/// </summary>
internal static class TestCulture
{
    /// <summary>
    /// Runs the given test with a decimal comma and U+2212 as the negative sign, as used by many cultures.
    /// </summary>
    /// <remarks>
    /// The culture is built by hand so that it doesn't depend on the globalization data of the machine.
    /// </remarks>
    public static async Task RunAsync(Func<Task> test)
    {
        var original = CultureInfo.CurrentCulture;
        var culture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
        culture.NumberFormat.NumberDecimalSeparator = ",";
        culture.NumberFormat.NumberGroupSeparator = ".";
        culture.NumberFormat.NegativeSign = "\u2212";

        try
        {
            CultureInfo.CurrentCulture = culture;
            await test();
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }
}
