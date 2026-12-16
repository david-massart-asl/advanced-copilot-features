using EventRegistration.API.Tests.Infrastructure;
using FluentAssertions;
using System.Net;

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
}
