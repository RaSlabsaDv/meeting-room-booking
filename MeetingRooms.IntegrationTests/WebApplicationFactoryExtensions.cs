using System.Net.Http.Headers;
using System.Net.Http.Json;
using MeetingRooms.Api.Contracts;
using Microsoft.AspNetCore.Mvc.Testing;

namespace MeetingRooms.IntegrationTests;

public static class WebApplicationFactoryExtensions
{
    public static async Task<HttpClient> CreateAuthenticatedClientAsync(
        this WebApplicationFactory<Program> factory, TestUser user)
    {
        var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(user.Email, user.Password));
        response.EnsureSuccessStatusCode();
        var login = (await response.Content.ReadFromJsonAsync<LoginResponse>())!;

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);
        return client;
    }
}
