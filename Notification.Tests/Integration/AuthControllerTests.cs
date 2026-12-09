using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace Zuhid.Notification.Tests.Integration;

// End-to-end tests through the real HTTP pipeline (routing, model binding). Each endpoint only
// queues a message for the background service to process, so the HTTP response body is always
// empty — assertions instead poll the Mailpit API of the local Mailpit (http://localhost:8025),
// which the dev SMTP setting (localhost:1025) delivers to. Set MAILPIT_URL to use another
// Mailpit. The Mailpit API is called with
// the same Smtp:Username and Smtp:Password the app sends mail with.
public class AuthControllerTests : IClassFixture<WebApplicationFactory<Program>>
{
    private static HttpClient MailpitClient = default!;
    private readonly HttpClient _client;

    public AuthControllerTests(WebApplicationFactory<Program> factory)
    {
        _client = factory.CreateClient();
        MailpitClient ??= CreateMailpitClient(factory.Services.GetRequiredService<IConfiguration>());
    }

    private static HttpClient CreateMailpitClient(IConfiguration configuration)
    {
        var client = new HttpClient
        {
            BaseAddress = new Uri(Environment.GetEnvironmentVariable("MAILPIT_URL") ?? "http://localhost:8025"),
        };
        var username = configuration["Smtp:Username"];
        if (!string.IsNullOrEmpty(username))
        {
            var credentials = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{username}:{configuration["Smtp:Password"]}"));
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", credentials);
        }
        return client;
    }

    // Polls Mailpit for a message sent to `to` with the given subject and returns its body
    // (HTML when there is one, otherwise plain text). Mailpit returns bodies already decoded.
    private static async Task<string> WaitForMessage(string to, string subject)
    {
        var query = Uri.EscapeDataString($"to:\"{to}\" subject:\"{subject}\"");
        for (var i = 0; i < 20; i++)
        {
            await Task.Delay(500);
            var response = await MailpitClient.GetAsync($"/api/v1/search?query={query}");
            if (!response.IsSuccessStatusCode)
            {
                continue;
            }

            using var search = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            foreach (var item in search.RootElement.GetProperty("messages").EnumerateArray())
            {
                // Search matches substrings, so check the subject exactly
                if (item.GetProperty("Subject").GetString() != subject)
                {
                    continue;
                }

                var id = item.GetProperty("ID").GetString();
                using var message = JsonDocument.Parse(await MailpitClient.GetStringAsync($"/api/v1/message/{id}"));
                var html = message.RootElement.GetProperty("HTML").GetString();
                return string.IsNullOrEmpty(html) ? message.RootElement.GetProperty("Text").GetString() ?? string.Empty : html;
            }
        }

        throw new TimeoutException($"No Mailpit message found for to:{to} subject:{subject}");
    }

    [Fact]
    public async Task VerifyEmail_QueuesMessage_SendsVerificationEmail()
    {
        // Arrange
        var email = $"verify_{Guid.NewGuid():N}@example.com";
        var token = Guid.NewGuid().ToString("N");
        var request = new { Email = email, AppUrl = "https://example.com", Token = token };
        // Act
        var response = await _client.PostAsJsonAsync("/Auth/VerifyEmail", request);
        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await WaitForMessage(email, "Verify Email");
        Assert.Contains(token, html);
        Assert.Contains($"https://example.com/account/verify-email/{Uri.EscapeDataString(email)}/{token}", html);
    }

    [Fact]
    public async Task VerifyPhone_QueuesMessage_SendsCodeToPhoneTestInbox()
    {
        // Arrange
        var phone = Random.Shared.Next(1000000000, int.MaxValue).ToString();
        var token = Guid.NewGuid().ToString("N")[..6];
        var request = new { Phone = phone, Token = token };
        // Act
        var response = await _client.PostAsJsonAsync("/Auth/VerifyPhone", request);
        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await WaitForMessage("phone@test.com", phone);
        Assert.Contains($"Your verification code is: {token}", body);
    }

    [Fact]
    public async Task SendTwoFactorEmail_QueuesMessage_SendsCodeEmail()
    {
        // Arrange
        var email = $"twofactor_{Guid.NewGuid():N}@example.com";
        var token = Random.Shared.Next(100000, 999999).ToString();
        var request = new { Email = email, Token = token };
        // Act
        var response = await _client.PostAsJsonAsync("/Auth/SendTwoFactorEmail", request);
        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await WaitForMessage(email, "Your verification code");
        Assert.Contains(token, html);
    }

    [Fact]
    public async Task SendTwoFactorSms_QueuesMessage_SendsCodeToPhoneTestInbox()
    {
        // Arrange
        var phone = Random.Shared.Next(1000000000, int.MaxValue).ToString();
        var token = Random.Shared.Next(100000, 999999).ToString();
        var request = new { Phone = phone, Token = token };
        // Act
        var response = await _client.PostAsJsonAsync("/Auth/SendTwoFactorSms", request);
        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await WaitForMessage("phone@test.com", phone);
        Assert.Contains($"Your two-factor authentication code is: {token}", body);
    }

    [Theory]
    [InlineData("/Auth/VerifyEmail")]
    [InlineData("/Auth/VerifyPhone")]
    [InlineData("/Auth/SendTwoFactorEmail")]
    [InlineData("/Auth/SendTwoFactorSms")]
    public async Task MissingRequiredFields_Returns400(string endpoint)
    {
        // Act
        var response = await _client.PostAsJsonAsync(endpoint, new { });
        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
