using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Accounting.Api.Hubs;
using Accounting.Application.Features.Auth;
using Accounting.Application.Features.Users;
using Microsoft.AspNetCore.SignalR.Client;
using Xunit;

namespace Accounting.Integration.Tests;

[Collection(PostgresIntegrationCollection.Name)]
public sealed class LanSyncHubTests(FinDeskWebApplicationFactory factory)
{
    [Fact]
    public async Task LanSyncHub_RequiresJwt_TracksServerAndClientWorkstations_AndUpdatesOnDisconnect()
    {
        using HttpClient httpClient = factory.CreateClient();

        // 1. Kết nối SignalR không có JWT phải bị từ chối (401)
        HubConnection anonymousConn = new HubConnectionBuilder()
            .WithUrl(new Uri(httpClient.BaseAddress!, "/hubs/lan-sync?machineName=ANON-PC"), options =>
            {
                options.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
            })
            .Build();

        await Assert.ThrowsAnyAsync<Exception>(() => anonymousConn.StartAsync());
        await anonymousConn.DisposeAsync();

        // 2. Đăng nhập bằng Admin và tạo 1 tài khoản SalesStaff cho máy trạm thứ 2
        AuthResponse adminAuth = await LoginAsync(httpClient, "admin", "Admin@123");
        httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminAuth.AccessToken);

        List<RoleDto>? roles = await httpClient.GetFromJsonAsync<List<RoleDto>>("/api/roles");
        Assert.NotNull(roles);
        Guid salesRoleId = roles.First(r => r.Name == "SalesStaff").Id;

        string suffix = Guid.NewGuid().ToString("N")[..6];
        string clientUsername = $"client_lan_{suffix}";
        HttpResponseMessage createResp = await httpClient.PostAsJsonAsync("/api/users", new CreateUserRequest(
            clientUsername,
            "Client@123",
            "Nhân viên Quầy 1",
            null,
            null,
            salesRoleId,
            true));
        createResp.EnsureSuccessStatusCode();

        AuthResponse clientAuth = await LoginAsync(httpClient, clientUsername, "Client@123");

        // 3. Mở 2 kết nối SignalR đồng thời: Máy chủ (Admin) + Máy trạm LAN (SalesStaff)
        TaskCompletionSource<IReadOnlyList<ConnectedClientInfo>> twoClientsReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<IReadOnlyList<ConnectedClientInfo>> oneClientRemaining = new(TaskCreationOptions.RunContinuationsAsynchronously);

        HubConnection serverConn = new HubConnectionBuilder()
            .WithUrl(new Uri(httpClient.BaseAddress!, "/hubs/lan-sync?machineName=MAY-CHU-SERVER"), options =>
            {
                options.AccessTokenProvider = () => Task.FromResult<string?>(adminAuth.AccessToken);
                options.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
            })
            .Build();

        serverConn.On<List<ConnectedClientInfo>>("ClientsUpdated", clients =>
        {
            if (clients.Count >= 2 &&
                clients.Any(c => c.MachineName == "MAY-CHU-SERVER") &&
                clients.Any(c => c.MachineName == "MAY-TRAM-QUAY-01"))
            {
                twoClientsReady.TrySetResult(clients);
            }
            else if (twoClientsReady.Task.IsCompleted &&
                     clients.Any(c => c.MachineName == "MAY-CHU-SERVER") &&
                     clients.All(c => c.MachineName != "MAY-TRAM-QUAY-01"))
            {
                oneClientRemaining.TrySetResult(clients);
            }
        });

        await serverConn.StartAsync();

        HubConnection workstationConn = new HubConnectionBuilder()
            .WithUrl(new Uri(httpClient.BaseAddress!, "/hubs/lan-sync?machineName=MAY-TRAM-QUAY-01"), options =>
            {
                options.AccessTokenProvider = () => Task.FromResult<string?>(clientAuth.AccessToken);
                options.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
            })
            .Build();

        await workstationConn.StartAsync();

        IReadOnlyList<ConnectedClientInfo> connected = await twoClientsReady.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Contains(connected, c => c.MachineName == "MAY-CHU-SERVER" && c.Role == "Admin");
        Assert.Contains(connected, c => c.MachineName == "MAY-TRAM-QUAY-01" && c.Role == "SalesStaff");

        // 4. Kiểm tra endpoint REST GET /api/lan/clients trả đúng 2 máy trạm online
        string lanJson = await httpClient.GetStringAsync("/api/lan/clients");
        using JsonDocument doc = JsonDocument.Parse(lanJson);
        Assert.True(doc.RootElement.GetProperty("clientCount").GetInt32() >= 2);

        // 5. Ngắt kết nối máy trạm và xác nhận Hub phát ClientsUpdated chính xác
        await workstationConn.DisposeAsync();
        IReadOnlyList<ConnectedClientInfo> remaining = await oneClientRemaining.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.DoesNotContain(remaining, c => c.MachineName == "MAY-TRAM-QUAY-01");

        await serverConn.DisposeAsync();
    }

    private static async Task<AuthResponse> LoginAsync(HttpClient client, string username, string password)
    {
        HttpResponseMessage resp = await client.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest(username, password));
        resp.EnsureSuccessStatusCode();
        AuthResponse? body = await resp.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.NotNull(body);
        return body;
    }
}
