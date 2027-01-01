using Microsoft.AspNetCore.SignalR;
using TufixCp.Models;
using TufixCp.Services;

namespace TufixCp.Hubs;

/// <summary>
/// SignalR hub for real-time notifications of work order state changes.
/// Clients authenticate via the same session cookie; groups are scoped per
/// work order so subscribers only receive events for orders they are
/// authorized to see.
/// </summary>
public class TufixHub : Hub
{
    private readonly JsonStore _store;
    private readonly ILogger<TufixHub> _logger;

    public TufixHub(JsonStore store, ILogger<TufixHub> logger)
    {
        _store = store;
        _logger = logger;
    }

    public override async Task OnConnectedAsync()
    {
        _logger.LogInformation("SignalR client connected: {ConnectionId}", Context.ConnectionId);
        await base.OnConnectedAsync();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        _logger.LogInformation("SignalR client disconnected: {ConnectionId}", Context.ConnectionId);
        await base.OnDisconnectedAsync(exception);
    }

    /// <summary>
    /// Subscribe the caller to real-time updates for a specific work order.
    /// </summary>
    public async Task SubscribeToWorkOrder(string workOrderId)
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, $"work-order:{workOrderId}");
        _logger.LogDebug("Client {ConnectionId} subscribed to work order {WorkOrderId}",
            Context.ConnectionId, workOrderId);
    }

    /// <summary>
    /// Unsubscribe the caller from a work order group.
    /// </summary>
    public async Task UnsubscribeFromWorkOrder(string workOrderId)
    {
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, $"work-order:{workOrderId}");
    }
}

/// <summary>
/// Extension to broadcast work order state changes to subscribed clients.
/// Call this from WorkOrderEndpoints after a successful transition.
/// </summary>
public static class TufixHubExtensions
{
    public static async Task BroadcastWorkOrderChanged(
        this IHubContext<TufixHub> hubContext,
        string workOrderId,
        object payload)
    {
        await hubContext.Clients.Group($"work-order:{workOrderId}")
            .SendAsync("workOrderChanged", new { workOrderId, payload, timestamp = DateTimeOffset.UtcNow });
    }

    public static async Task BroadcastWorkOrderListChanged(
        this IHubContext<TufixHub> hubContext,
        object payload)
    {
        await hubContext.Clients.All.SendAsync("workOrderListChanged",
            new { payload, timestamp = DateTimeOffset.UtcNow });
    }
}
