// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Microsoft.Extensions.AI;

internal sealed class TestTelemetryContent : AIContent
{
    public string? DisplayText { get; set; }

    [JsonIgnore]
    public string? ProviderData { get; set; }

    internal sealed class Converter : JsonConverter<TestTelemetryContent>
    {
        public override TestTelemetryContent? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            throw new NotSupportedException();

        public override void Write(Utf8JsonWriter writer, TestTelemetryContent value, JsonSerializerOptions options)
        {
            writer.WriteStartObject();
            writer.WriteString("custom_text", value.DisplayText);
            writer.WriteEndObject();
        }
    }
}
