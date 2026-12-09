using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using SurveyJsAspNetCore.Data;
using SurveyJsAspNetCore.Relay;

namespace SurveyJsAspNetCore.Endpoints;

/// <summary>
/// Edit Forms Together: the relay behind CollaborationPlugin from survey-creator-core/collaboration, a WebSocket
/// endpoint in this app. Wire protocol: https://github.com/surveyjs/collaborative-form-editing (PROTOCOL.md).
/// The rooms are in Relay/EditRoom.cs. Saving is unchanged: Creator's Save button calls PUT /api/forms/{id}.
/// </summary>
public static class EditTogether
{
    public static IEndpointRouteBuilder MapEditTogether(this IEndpointRouteBuilder app)
    {
        #region sjs:edit-together.server
        // Keep edits in order so that new participants can replay them
        app.Map("/ws/forms/{formId:regex(^[A-Za-z0-9_-]{{1,64}}$)}", async (string formId, string? name, HttpContext context,
            IAuthorizationService auth, EditRooms rooms, RequestStorage storage) =>
        {
            if (!context.WebSockets.IsWebSocketRequest) return Results.Json(new { error = "Expected a WebSocket request" }, statusCode: 400);
            // Demo only: the demo_user cookie stands in for your real session check here. Editing is for editors (edit-forms)
            if (!(await auth.AuthorizeAsync(context.User, "edit-forms")).Succeeded)
                return Results.Json(new { error = "You don't have editor rights: only editors can change forms" }, statusCode: 403);
            var database = storage.DatabasePath;
            var room = await rooms.OpenAsync(RoomKey.For(storage, formId), () => SavedDefinitionAsync(database, formId));

            using var socket = await context.WebSockets.AcceptWebSocketAsync();
            await using var me = new Participant(socket, DisplayName(name, context.User.Identity!.Name!));
            room.Join(me);
            // Initialize the editor before sending presence updates
            me.Send(new { type = "init", clientId = me.Id, colorIndex = me.Slot, color = EditRoom.Palette[me.Slot], seed = room.Seed, log = room.Log() });
            if (room.Roster(me) is { Count: > 0 } peers) me.Send(new { type = "presence-sync", peers });
            try
            {
                await foreach (var raw in me.ReceiveAsync(context.RequestAborted))
                {
                    // Preserve empty JSON objects when forwarding messages
                    var message = Parse(raw);
                    switch (message?["type"] is JsonValue type && type.TryGetValue(out string? kind) ? kind : null)
                    {
                        case "append" when message!["payload"] is not null:
                            room.Append(me, message["payload"]);
                            break;
                        case "presence" when message!["state"] is not null && raw.Length <= 4096:
                            me.State = message["state"];
                            room.Broadcast(me, new { type = "presence", peer = EditRoom.Peer(me) });
                            break;
                    }
                }
            }
            finally
            {
                // Give participants a short window to reconnect before discarding the empty room
                room.Leave(me);
            }
            return Results.Empty;
        });
        #endregion
        return app;
    }

    /// <summary>The definition saved through creator-load-save, or an empty one for a new form.</summary>
    private static async Task<JsonNode> SavedDefinitionAsync(string database, string formId)
    {
        await using var db = SurveyDbSetup.Open(database);
        var json = await db.Forms.Where(f => f.Key == formId).Select(f => f.Json).SingleOrDefaultAsync();
        return (json is null ? null : JsonNode.Parse(json)) ?? new JsonObject();
    }

    private static string DisplayName(string? name, string fallback) =>
        string.IsNullOrWhiteSpace(name) ? fallback : name.Trim()[..Math.Min(name.Trim().Length, 32)];

    private static JsonObject? Parse(string raw)
    {
        try
        {
            return JsonNode.Parse(raw) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
