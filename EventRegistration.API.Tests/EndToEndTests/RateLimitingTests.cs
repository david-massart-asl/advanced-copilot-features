using EventRegistration.API.Tests.Infrastructure;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using System.Net;
using System.Security.Cryptography;

namespace EventRegistration.API.Tests.EndToEndTests;

public class RateLimitingTests
{
    [Fact]
    public async Task GlobalLimit_ShouldShareQuotaAcrossRoutesButNotClientIps()
    {
        await using var factory = new EventRegistrationApiFactory();
        var server = factory.Server;

        async Task<HttpStatusCode> GetAsync(IPAddress address, string path)
        {
            var context = await server.SendAsync(context =>
            {
                context.Connection.RemoteIpAddress = address;
                context.Request.Scheme = "https";
                context.Request.Method = "GET";
                context.Request.Path = path;
            });
            return (HttpStatusCode)context.Response.StatusCode;
        }

        for (var i = 0; i < 60; i++)
        {
            (await GetAsync(IPAddress.Loopback, "/api/events")).Should().Be(HttpStatusCode.OK);
        }

        (await GetAsync(IPAddress.Loopback, "/api/events/1")).Should().Be(HttpStatusCode.TooManyRequests);
        (await GetAsync(IPAddress.IPv6Loopback, "/api/events")).Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task UiLimit_ShouldRequireValidKeyAndUseSeparateQuota()
    {
        var key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        await using var factory = new EventRegistrationApiFactory().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("RateLimiting:UiApiKey", key);
            builder.UseSetting("RateLimiting:UiPermitLimit", "3");
        });
        var server = factory.Server;

        async Task<HttpStatusCode> GetAsync(IPAddress address, string? authorization)
        {
            var context = await server.SendAsync(context =>
            {
                context.Connection.RemoteIpAddress = address;
                context.Request.Scheme = "https";
                context.Request.Method = "GET";
                context.Request.Path = "/api/events";
                if (authorization is not null)
                    context.Request.Headers.Authorization = authorization;
            });
            return (HttpStatusCode)context.Response.StatusCode;
        }

        for (var i = 0; i < 60; i++)
            (await GetAsync(IPAddress.Loopback, "Bearer" + " invalid")).Should().Be(HttpStatusCode.OK);

        (await GetAsync(IPAddress.Loopback, null)).Should().Be(HttpStatusCode.TooManyRequests);
        (await GetAsync(IPAddress.Loopback, "Bearer" + " " + key)).Should().Be(HttpStatusCode.OK);
        (await GetAsync(IPAddress.IPv6Loopback, "Bearer" + " " + key)).Should().Be(HttpStatusCode.OK);
        (await GetAsync(IPAddress.Loopback, "Bearer" + " " + key)).Should().Be(HttpStatusCode.OK);
        (await GetAsync(IPAddress.Loopback, "Bearer" + " " + key)).Should().Be(HttpStatusCode.TooManyRequests);
        (await GetAsync(IPAddress.IPv6Loopback, null)).Should().Be(HttpStatusCode.OK);
    }
}
