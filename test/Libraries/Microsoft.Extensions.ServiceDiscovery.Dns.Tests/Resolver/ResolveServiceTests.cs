// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Net;
using Xunit;

namespace Microsoft.Extensions.ServiceDiscovery.Dns.Resolver.Tests;

public class ResolveServiceTests : LoopbackDnsTestBase
{
    public ResolveServiceTests(ITestOutputHelper output) : base(output)
    {
    }

    [Fact]
    public async Task ResolveService_Simple_Success()
    {
        IPAddress address = IPAddress.Parse("172.213.245.111");
        _ = DnsServer.ProcessUdpRequest(builder =>
        {
            builder.Answers.AddService("_s0._tcp.example.com", 3600, 1, 2, 8080, "www.example.com");
            builder.Additionals.AddAddress("www.example.com", 3600, address);
            return Task.CompletedTask;
        });

        ServiceResult[] results = await Resolver.ResolveServiceAsync("_s0._tcp.example.com");

        ServiceResult result = Assert.Single(results);
        Assert.Equal("www.example.com", result.Target);
        Assert.Equal(1, result.Priority);
        Assert.Equal(2, result.Weight);
        Assert.Equal(8080, result.Port);

        AddressResult addressResult = Assert.Single(result.Addresses);
        Assert.Equal(address, addressResult.Address);
    }

    [Fact]
    public async Task ResolveService_IgnoresMalformedAdditionalAddressRecords()
    {
        IPAddress validAddress = IPAddress.Parse("172.213.245.111");
        EncodedDomainName targetName = new([
            "www"u8.ToArray(),
            "example"u8.ToArray(),
            "com"u8.ToArray(),
        ]);
        _ = DnsServer.ProcessUdpRequest(builder =>
        {
            builder.Answers.AddService("_s0._tcp.example.com", 3600, 1, 2, 8080, "www.example.com");
            builder.Additionals.Add(new DnsResourceRecord(targetName, QueryType.A, QueryClass.Internet, 3600, new byte[] { 1, 2, 3 }));
            builder.Additionals.Add(new DnsResourceRecord(targetName, QueryType.AAAA, QueryClass.Internet, 3600, new byte[] { 1, 2, 3, 4 }));
            builder.Additionals.AddAddress("www.example.com", 3600, validAddress);
            return Task.CompletedTask;
        });

        ServiceResult[] results = await Resolver.ResolveServiceAsync("_s0._tcp.example.com");

        ServiceResult result = Assert.Single(results);
        AddressResult addressResult = Assert.Single(result.Addresses);
        Assert.Equal(validAddress, addressResult.Address);
    }
}
