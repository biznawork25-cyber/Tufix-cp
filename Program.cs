using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.ConfigureKestrel(options =>
{
    options.ListenLocalhost(5080);
    options.Limits.MaxRequestBodySize = 64 * 1024;
});

var app = builder.Build();
var dataPath = Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
    "TufixCP",
    "data.json");
var store = await JsonStore.OpenAsync(dataPath);
var bootstrapCode = await store.ReadAsync(data => data.Users.Count == 0
    ? NewToken()
    : null);
var dummyUser = CreateUser("dummyaccount", "NotARealPassword-OnlyForTiming", "technician");
var sessions = new ConcurrentDictionary<string, SessionInfo>();
var loginFailures = new ConcurrentDictionary<string, LoginFailure>();
var moduleCategories = new[]
{
    "Infotainment",
    "Instrument cluster",
    "Gateway",
    "Body and comfort",
    "ADAS",
    "Lighting",
    "Drivetrain",
    "Other"
};
var roles = new[] { "administrator", "technician", "reviewer" };

Console.WriteLine("Tufix CP Desk is listening at http://localhost:5080");
Console.WriteLine($"Local data file: {dataPath}");
Console.WriteLine("This offline app does not connect to vehicle networks or OEM services.");
if (bootstrapCode is not null)
{
    Console.WriteLine($"One-time administrator setup code: {bootstrapCode}");
}
else
{
    Console.WriteLine("User accounts are enabled. Sign in with an administrator-created account.");
}

app.Use(async (context, next) =>
{
    context.Response.Headers.ContentSecurityPolicy =
        "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; " +
        "connect-src 'self'; object-src 'none'; base-uri 'self'; frame-ancestors 'none'; form-action 'self'";
    context.Response.Headers.XContentTypeOptions = "nosniff";
    context.Response.Headers.XFrameOptions = "DENY";
    context.Response.Headers["Referrer-Policy"] = "no-referrer";
    context.Response.Headers.CacheControl = "no-store";

    if (context.Request.Path.StartsWithSegments("/api"))
    {
        var path = context.Request.Path.Value ?? "";
        var publicRoute = path.Equals("/api/auth", StringComparison.OrdinalIgnoreCase) ||
            path.Equals("/api/setup-status", StringComparison.OrdinalIgnoreCase) ||
            path.Equals("/api/bootstrap", StringComparison.OrdinalIgnoreCase);
        if (context.Request.Method is not "GET" and not "HEAD")
        {
            var origin = context.Request.Headers.Origin.ToString();
            var expectedOrigin = $"{context.Request.Scheme}://{context.Request.Host}";
            if (!string.Equals(origin, expectedOrigin, StringComparison.OrdinalIgnoreCase))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                await context.Response.WriteAsJsonAsync(new { error = "A same-origin request is required." });
                return;
            }
        }

        if (!publicRoute)
        {
            var sessionId = context.Request.Cookies["tufix-session"];
            if (string.IsNullOrEmpty(sessionId) ||
                !sessions.TryGetValue(sessionId, out var session) ||
                session.ExpiresAt <= DateTimeOffset.UtcNow)
            {
                if (!string.IsNullOrEmpty(sessionId))
                {
                    sessions.TryRemove(sessionId, out _);
                }

                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                await context.Response.WriteAsJsonAsync(new { error = "Sign in to use the local workspace." });
                return;
            }

            var user = await store.ReadAsync(data => data.Users.FirstOrDefault(item =>
                item.Id == session.UserId && item.IsActive));
            if (user is null)
            {
                sessions.TryRemove(sessionId, out _);
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                await context.Response.WriteAsJsonAsync(new { error = "This account is disabled." });
                return;
            }

            context.Items["user"] = user;
        }
    }

    await next();
});

app.UseDefaultFiles();
app.UseStaticFiles();

app.MapGet("/api/setup-status", async () =>
    Results.Ok(new { needsAdministrator = await store.ReadAsync(data => data.Users.Count == 0) }));

app.MapPost("/api/bootstrap", async (BootstrapInput input, HttpContext context) =>
{
    if (bootstrapCode is null || !FixedEquals(input.SetupCode, bootstrapCode) ||
        !IsValidUsername(input.Username) || !IsValidPassword(input.Password))
    {
        return Results.Unauthorized();
    }

    var user = CreateUser(input.Username!.Trim(), input.Password!, "administrator");
    var created = await store.UpdateAsync(data =>
    {
        if (data.Users.Count != 0)
        {
            return false;
        }

        data.Users.Add(user);
        AddAudit(data, "account.bootstrap", "user", user.Id, user);
        return true;
    });
    if (!created)
    {
        return Results.Conflict(new { error = "Administrator setup has already been completed." });
    }

    bootstrapCode = null;
    CreateSession(user, context);
    return Results.Ok(new { user = PublicUser.From(user) });
});

app.MapPost("/api/auth", async (LoginInput input, HttpContext context) =>
{
    var address = context.Connection.RemoteIpAddress?.ToString() ?? "local";
    var now = DateTimeOffset.UtcNow;
    var failure = loginFailures.GetOrAdd(address, _ => new LoginFailure(0, DateTimeOffset.MinValue));
    if (failure.LockedUntil > now)
    {
        return Results.Problem("Too many sign-in attempts. Try again after the temporary lockout.", statusCode: 429);
    }

    var user = await store.ReadAsync(data => data.Users.FirstOrDefault(item =>
        string.Equals(item.Username, input.Username?.Trim(), StringComparison.OrdinalIgnoreCase)));
    var validPassword = VerifyPassword(input.Password, user ?? dummyUser);
    if (user is null || !user.IsActive || !validPassword)
    {
        var count = failure.LockedUntil == DateTimeOffset.MinValue ? failure.Count + 1 : 1;
        loginFailures[address] = new LoginFailure(count, count >= 5 ? now.AddMinutes(5) : DateTimeOffset.MinValue);
        return Results.Unauthorized();
    }

    loginFailures.TryRemove(address, out _);
    CreateSession(user, context);
    return Results.Ok(new { user = PublicUser.From(user) });
});

app.MapPost("/api/logout", (HttpContext context) =>
{
    var sessionId = context.Request.Cookies["tufix-session"];
    if (!string.IsNullOrEmpty(sessionId))
    {
        sessions.TryRemove(sessionId, out _);
    }

    context.Response.Cookies.Delete("tufix-session", new CookieOptions
    {
        HttpOnly = true,
        SameSite = SameSiteMode.Strict,
        Secure = context.Request.IsHttps,
        Path = "/"
    });
    return Results.NoContent();
});

app.MapPost("/api/account/password", async (PasswordChangeInput input, HttpContext context) =>
{
    var actor = CurrentUser(context);
    if (!VerifyPassword(input.CurrentPassword, actor) || !IsValidPassword(input.NewPassword))
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["password"] = ["The current password must be correct and the new password must be 14–128 characters."]
        });
    }

    var changed = await store.UpdateAsync(data =>
    {
        var index = data.Users.FindIndex(item => item.Id == actor.Id && item.IsActive);
        if (index < 0 || !VerifyPassword(input.CurrentPassword, data.Users[index]))
        {
            return false;
        }

        var updated = CreateUserWithId(actor.Id, actor.Username, input.NewPassword!, actor.Role, actor.CreatedAt);
        data.Users[index] = updated;
        AddAudit(data, "account.password-changed", "user", actor.Id, actor);
        return true;
    });
    if (!changed)
    {
        return Results.Unauthorized();
    }

    foreach (var session in sessions.Where(item => item.Value.UserId == actor.Id).Select(item => item.Key))
    {
        sessions.TryRemove(session, out _);
    }

    var updatedUser = await store.ReadAsync(data => data.Users.FirstOrDefault(item =>
        item.Id == actor.Id && item.IsActive));
    if (updatedUser is null)
    {
        return Results.Unauthorized();
    }

    CreateSession(updatedUser, context);
    return Results.Ok(new { ok = true });
});

app.MapGet("/api/state", async (HttpContext context) =>
{
    var actor = CurrentUser(context);
    var snapshot = await store.ReadAsync(data => new StateResponse(
        data.Vehicles.OrderByDescending(item => item.CreatedAt).ToArray(),
        data.Modules.OrderByDescending(item => item.CreatedAt).ToArray(),
        data.WorkOrders.OrderByDescending(item => item.CreatedAt).ToArray(),
        data.OwnershipCases.OrderByDescending(item => item.CreatedAt).ToArray(),
        data.Referrals.OrderByDescending(item => item.CreatedAt).ToArray(),
        actor.Role == "administrator"
            ? data.Users.OrderBy(item => item.Username).Select(PublicUser.From).ToArray()
            : [],
        actor.Role is "administrator" or "reviewer"
            ? data.AuditEvents.OrderByDescending(item => item.CreatedAt).Take(250).ToArray()
            : data.AuditEvents.Where(item => item.ActorId == actor.Id)
                .OrderByDescending(item => item.CreatedAt).Take(250).ToArray(),
        PublicUser.From(actor)));
    return Results.Ok(snapshot);
});

app.MapPost("/api/users", async (UserInput input, HttpContext context) =>
{
    var actor = CurrentUser(context);
    if (actor.Role != "administrator")
    {
        return Results.Problem("Your account role does not permit this action.", statusCode: 403);
    }

    if (!IsValidUsername(input.Username) || !IsValidPassword(input.Password) ||
        !roles.Contains(input.Role ?? "", StringComparer.Ordinal))
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["account"] = ["Use a 3–32 character username, a 14–128 character password, and a valid role."]
        });
    }

    var user = CreateUser(input.Username!.Trim(), input.Password!, input.Role!);
    var created = await store.UpdateAsync(data =>
    {
        if (data.Users.Any(item => string.Equals(item.Username, user.Username, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        data.Users.Add(user);
        AddAudit(data, "account.created", "user", user.Id, actor);
        return true;
    });
    return created
        ? Results.Created($"/api/users/{user.Id}", PublicUser.From(user))
        : Results.Conflict(new { error = "That username already exists." });
});

app.MapPatch("/api/users/{id}", async (string id, UserUpdateInput input, HttpContext context) =>
{
    var actor = CurrentUser(context);
    if (actor.Role != "administrator")
    {
        return Results.Problem("Your account role does not permit this action.", statusCode: 403);
    }

    if (!roles.Contains(input.Role ?? "", StringComparer.Ordinal))
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["role"] = ["Choose a valid role."]
        });
    }

    var outcome = await store.UpdateAsync(data =>
    {
        var index = data.Users.FindIndex(item => item.Id == id);
        if (index < 0)
        {
            return (UserUpdateResult?)null;
        }

        var existing = data.Users[index];
        if (existing.Id == actor.Id && (!input.IsActive || input.Role != "administrator"))
        {
            return new UserUpdateResult(null, "You cannot disable or demote your own administrator account.");
        }

        var remainingAdmins = data.Users.Count(item =>
            item.Role == "administrator" && item.IsActive && item.Id != id);
        if (existing.Role == "administrator" && existing.IsActive &&
            (input.Role != "administrator" || !input.IsActive) && remainingAdmins == 0)
        {
            return new UserUpdateResult(null, "At least one active administrator must remain.");
        }

        var updated = existing with { Role = input.Role!, IsActive = input.IsActive };
        data.Users[index] = updated;
        AddAudit(data, "account.updated", "user", id, actor);
        return new UserUpdateResult(updated, null);
    });
    if (outcome is null)
    {
        return Results.NotFound();
    }

    if (outcome.Error is not null)
    {
        return Results.Conflict(new { error = outcome.Error });
    }

    if (!outcome.User!.IsActive)
    {
        foreach (var session in sessions.Where(item => item.Value.UserId == id).Select(item => item.Key))
        {
            sessions.TryRemove(session, out _);
        }
    }

    return Results.Ok(PublicUser.From(outcome.User!));
});

app.MapPost("/api/vehicles", async (VehicleInput input, HttpContext context) =>
{
    var actor = CurrentUser(context);
    if (!CanManageRecords(actor))
    {
        return Results.Problem("Your account role does not permit this action.", statusCode: 403);
    }

    var errors = new Dictionary<string, string[]>();
    AddTextError(errors, "label", input.Label, 1, 60);
    AddTextError(errors, "make", input.Make, 1, 40);
    AddTextError(errors, "model", input.Model, 1, 50);
    if (!IsVinSuffix(input.VinSuffix))
    {
        errors["vinSuffix"] = ["Enter only the final four VIN characters (excluding I, O, and Q)."];
    }

    if (input.Year is < 1950 || input.Year > DateTime.UtcNow.Year + 2)
    {
        errors["year"] = ["Enter a valid model year."];
    }

    if (errors.Count != 0)
    {
        return Results.ValidationProblem(errors);
    }

    var vehicle = new Vehicle(Guid.NewGuid().ToString("N"), input.Label!.Trim(),
        input.VinSuffix!.Trim().ToUpperInvariant(), input.Make!.Trim(), input.Model!.Trim(),
        input.Year, DateTimeOffset.UtcNow, actor.Id);
    await store.UpdateAsync(data =>
    {
        data.Vehicles.Add(vehicle);
        AddAudit(data, "vehicle.created", "vehicle", vehicle.Id, actor);
        return true;
    });
    return Results.Created($"/api/vehicles/{vehicle.Id}", vehicle);
});

app.MapPost("/api/modules", async (ModuleInput input, HttpContext context) =>
{
    var actor = CurrentUser(context);
    if (!CanManageRecords(actor))
    {
        return Results.Problem("Your account role does not permit this action.", statusCode: 403);
    }

    var errors = new Dictionary<string, string[]>();
    AddTextError(errors, "name", input.Name, 1, 60);
    if (!IsFourCharacterSuffix(input.SerialSuffix))
    {
        errors["serialSuffix"] = ["Enter a four-character inventory suffix, not a full serial number."];
    }

    if (!moduleCategories.Contains(input.Category ?? string.Empty, StringComparer.Ordinal))
    {
        errors["category"] = ["Choose a supported module category."];
    }

    if (input.BoundVehicleId is not null &&
        !await store.ReadAsync(data => data.Vehicles.Any(vehicle => vehicle.Id == input.BoundVehicleId)))
    {
        errors["boundVehicleId"] = ["Choose a vehicle in this workspace or leave the module unbound."];
    }

    if (errors.Count != 0)
    {
        return Results.ValidationProblem(errors);
    }

    var module = new ProtectedModule(Guid.NewGuid().ToString("N"), input.Name!.Trim(),
        input.Category!, input.SerialSuffix!.Trim().ToUpperInvariant(), input.BoundVehicleId,
        input.IsProtected, DateTimeOffset.UtcNow, actor.Id);
    await store.UpdateAsync(data =>
    {
        data.Modules.Add(module);
        AddAudit(data, "module.created", "module", module.Id, actor);
        return true;
    });
    return Results.Created($"/api/modules/{module.Id}", module);
});

app.MapPost("/api/work-orders", async (WorkOrderInput input, HttpContext context) =>
{
    var actor = CurrentUser(context);
    if (!CanManageRecords(actor))
    {
        return Results.Problem("Your account role does not permit this action.", statusCode: 403);
    }

    var errors = new Dictionary<string, string[]>();
    AddTextError(errors, "summary", input.Summary, 5, 240);
    var linksExist = await store.ReadAsync(data =>
        data.Vehicles.Any(vehicle => vehicle.Id == input.VehicleId) &&
        data.Modules.Any(module => module.Id == input.ModuleId));
    if (!linksExist)
    {
        errors["vehicleId"] = ["Select an existing vehicle and module."];
    }

    if (errors.Count != 0)
    {
        return Results.ValidationProblem(errors);
    }

    var workOrder = new WorkOrder(Guid.NewGuid().ToString("N"), input.VehicleId!,
        input.ModuleId!, input.Summary!.Trim(), "intake", "pending", null, null,
        null, null, null, null, null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, actor.Id);
    await store.UpdateAsync(data =>
    {
        data.WorkOrders.Add(workOrder);
        AddAudit(data, "work-order.created", "work-order", workOrder.Id, actor);
        return true;
    });
    return Results.Created($"/api/work-orders/{workOrder.Id}", workOrder);
});

app.MapPatch("/api/work-orders/{id}/status", async (string id, WorkOrderStatusInput input, HttpContext context) =>
{
    var actor = CurrentUser(context);
    if (!CanManageRecords(actor))
    {
        return Results.Problem("Your account role does not permit this action.", statusCode: 403);
    }

    var updated = await store.UpdateAsync(data =>
    {
        var index = data.WorkOrders.FindIndex(item => item.Id == id);
        if (index < 0)
        {
            return new WorkOrderActionResult(null, "Work order not found.");
        }

        var current = data.WorkOrders[index];
        var allowed = (current.Status == "intake" && input.Status == "compatibility-review") ||
            (current.Status == "referred" && input.Status == "closed");
        if (!allowed)
        {
            return new WorkOrderActionResult(null, "That workflow transition is not allowed.");
        }

        var next = current with { Status = input.Status!, UpdatedAt = DateTimeOffset.UtcNow };
        data.WorkOrders[index] = next;
        AddAudit(data, "work-order.status-changed", "work-order", id, actor);
        return new WorkOrderActionResult(next, null);
    });
    if (updated.Error is not null)
    {
        return updated.Error == "Work order not found." ? Results.NotFound() : Results.Conflict(new { error = updated.Error });
    }

    return Results.Ok(updated.WorkOrder);
});

app.MapPost("/api/work-orders/{id}/compatibility", async (string id, CompatibilityInput input, HttpContext context) =>
{
    var actor = CurrentUser(context);
    if (!CanManageRecords(actor))
    {
        return Results.Problem("Your account role does not permit this action.", statusCode: 403);
    }

    if (string.IsNullOrWhiteSpace(input.Note) || input.Note.Trim().Length > 240)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["note"] = ["Provide a concise compatibility finding (up to 240 characters)."]
        });
    }

    var result = await store.UpdateAsync(data =>
    {
        var index = data.WorkOrders.FindIndex(item => item.Id == id);
        if (index < 0)
        {
            return new WorkOrderActionResult(null, "Work order not found.");
        }

        var current = data.WorkOrders[index];
        if (current.Status != "compatibility-review")
        {
            return new WorkOrderActionResult(null, "Start compatibility review before recording a finding.");
        }

        var status = input.Compatible ? "ownership-review" : "blocked";
        var next = current with
        {
            Status = status,
            CompatibilityStatus = input.Compatible ? "compatible" : "incompatible",
            CompatibilityNote = input.Note.Trim(),
            CompatibilityReviewedBy = actor.Id,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        data.WorkOrders[index] = next;
        AddAudit(data, "work-order.compatibility-recorded", "work-order", id, actor);
        return new WorkOrderActionResult(next, null);
    });
    if (result.Error is not null)
    {
        return result.Error == "Work order not found." ? Results.NotFound() : Results.Conflict(new { error = result.Error });
    }

    return Results.Ok(result.WorkOrder);
});

app.MapPost("/api/work-orders/{id}/ownership-cases", async (string id, OwnershipInput input, HttpContext context) =>
{
    var actor = CurrentUser(context);
    if (!CanManageRecords(actor))
    {
        return Results.Problem("Your account role does not permit this action.", statusCode: 403);
    }

    if (!IsFourCharacterSuffix(input.ReferenceSuffix) ||
        !new[] { "registration", "insurance", "authorization" }.Contains(input.DocumentType ?? "", StringComparer.Ordinal) ||
        string.IsNullOrWhiteSpace(input.Note) || input.Note.Trim().Length > 240 ||
        !input.RegistrationSeen || !input.IdentityMatched || !input.AuthorityConfirmed)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["evidence"] = ["Select a document type, enter only its final four reference characters, confirm all three evidence checks, and add a short note."]
        });
    }

    var result = await store.UpdateAsync(data =>
    {
        var index = data.WorkOrders.FindIndex(item => item.Id == id);
        if (index < 0)
        {
            return new OwnershipCreateResult(null, "Work order not found.");
        }

        var order = data.WorkOrders[index];
        if (order.Status != "ownership-review" || order.CompatibilityStatus != "compatible")
        {
            return new OwnershipCreateResult(null, "A compatible work order must be in ownership review.");
        }

        if (order.OwnershipCaseId is not null &&
            data.OwnershipCases.Any(item => item.Id == order.OwnershipCaseId &&
                item.Status is "pending" or "approved"))
        {
            return new OwnershipCreateResult(null, "An ownership case is already pending or approved for this work order.");
        }

        var ownershipCase = new OwnershipCase(Guid.NewGuid().ToString("N"), id, order.VehicleId,
            input.DocumentType!, input.ReferenceSuffix!.Trim().ToUpperInvariant(), true, true, true,
            input.Note.Trim(), "pending", actor.Id, null, null, null, DateTimeOffset.UtcNow);
        data.OwnershipCases.Add(ownershipCase);
        data.WorkOrders[index] = order with { OwnershipCaseId = ownershipCase.Id, UpdatedAt = DateTimeOffset.UtcNow };
        AddAudit(data, "ownership.submitted", "ownership-case", ownershipCase.Id, actor);
        return new OwnershipCreateResult(ownershipCase, null);
    });
    if (result.Error is not null)
    {
        return result.Error == "Work order not found." ? Results.NotFound() : Results.Conflict(new { error = result.Error });
    }

    return Results.Created($"/api/ownership-cases/{result.Case!.Id}", result.Case);
});

app.MapPost("/api/ownership-cases/{id}/review", async (string id, OwnershipReviewInput input, HttpContext context) =>
{
    var actor = CurrentUser(context);
    if (actor.Role is not "administrator" and not "reviewer")
    {
        return Results.Problem("Your account role does not permit this action.", statusCode: 403);
    }

    if (!input.RecheckedEvidence || string.IsNullOrWhiteSpace(input.Note) ||
        input.Note.Trim().Length < 5 || input.Note.Trim().Length > 240)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["review"] = ["Confirm that evidence was independently rechecked and enter a 5–240 character decision note."]
        });
    }

    var result = await store.UpdateAsync(data =>
    {
        var index = data.OwnershipCases.FindIndex(item => item.Id == id);
        if (index < 0)
        {
            return new OwnershipReviewResult(null, "Ownership case not found.");
        }

        var current = data.OwnershipCases[index];
        if (current.Status != "pending")
        {
            return new OwnershipReviewResult(null, "Only pending ownership cases can be reviewed.");
        }

        if (current.SubmittedBy == actor.Id)
        {
            return new OwnershipReviewResult(null, "The submitter cannot review their own ownership evidence.");
        }

        if (input.Decision is not "approved" and not "rejected")
        {
            return new OwnershipReviewResult(null, "Choose approve or reject.");
        }

        var reviewed = current with
        {
            Status = input.Decision!,
            ReviewedBy = actor.Id,
            ReviewNote = input.Note.Trim(),
            ReviewedAt = DateTimeOffset.UtcNow
        };
        data.OwnershipCases[index] = reviewed;
        var orderIndex = data.WorkOrders.FindIndex(item => item.Id == current.WorkOrderId);
        if (orderIndex >= 0 && input.Decision == "approved")
        {
            data.WorkOrders[orderIndex] = data.WorkOrders[orderIndex] with
            {
                Status = "approval-review",
                OwnershipCaseId = current.Id,
                OwnershipReviewedBy = actor.Id,
                UpdatedAt = DateTimeOffset.UtcNow
            };
        }

        AddAudit(data, $"ownership.{input.Decision}", "ownership-case", id, actor);
        return new OwnershipReviewResult(reviewed, null);
    });
    if (result.Error is not null)
    {
        return result.Error == "Ownership case not found." ? Results.NotFound() : Results.Conflict(new { error = result.Error });
    }

    return Results.Ok(result.Case);
});

app.MapPost("/api/work-orders/{id}/approve", async (ApprovalInput input, string id, HttpContext context) =>
{
    var actor = CurrentUser(context);
    if (actor.Role is not "administrator" and not "reviewer")
    {
        return Results.Problem("Your account role does not permit this action.", statusCode: 403);
    }

    if (string.IsNullOrWhiteSpace(input.Note) || input.Note.Trim().Length < 5 || input.Note.Trim().Length > 240)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["note"] = ["Enter a 5–240 character approval rationale."]
        });
    }

    var result = await store.UpdateAsync(data =>
    {
        var index = data.WorkOrders.FindIndex(item => item.Id == id);
        if (index < 0)
        {
            return new WorkOrderActionResult(null, "Work order not found.");
        }

        var current = data.WorkOrders[index];
        var ownershipCase = data.OwnershipCases.FirstOrDefault(item => item.Id == current.OwnershipCaseId);
        if (current.Status != "approval-review" || current.CompatibilityStatus != "compatible" ||
            ownershipCase?.Status != "approved")
        {
            return new WorkOrderActionResult(null, "Compatible assessment and approved ownership evidence are required.");
        }

        if (current.CreatedBy == actor.Id || current.OwnershipReviewedBy == actor.Id)
        {
            return new WorkOrderActionResult(null, "Referral approval must be made by an independent reviewer.");
        }

        var next = current with
        {
            Status = "approved-for-referral",
            ReferralApprovedBy = actor.Id,
            ReferralApprovalNote = input.Note.Trim(),
            UpdatedAt = DateTimeOffset.UtcNow
        };
        data.WorkOrders[index] = next;
        AddAudit(data, "work-order.referral-approved", "work-order", id, actor);
        return new WorkOrderActionResult(next, null);
    });
    if (result.Error is not null)
    {
        return result.Error == "Work order not found." ? Results.NotFound() : Results.Conflict(new { error = result.Error });
    }

    return Results.Ok(result.WorkOrder);
});

app.MapPost("/api/work-orders/{id}/refer", async (ReferralInput input, string id, HttpContext context) =>
{
    var actor = CurrentUser(context);
    if (!CanManageRecords(actor))
    {
        return Results.Problem("Your account role does not permit this action.", statusCode: 403);
    }

    if (string.IsNullOrWhiteSpace(input.ProviderName) || input.ProviderName.Trim().Length > 100 ||
        !IsFourCharacterSuffix(input.ReferenceSuffix))
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["referral"] = ["Enter the authorized provider name and only the final four characters of its referral reference."]
        });
    }

    var result = await store.UpdateAsync(data =>
    {
        var index = data.WorkOrders.FindIndex(item => item.Id == id);
        if (index < 0)
        {
            return new ReferralCreateResult(null, "Work order not found.");
        }

        var order = data.WorkOrders[index];
        if (order.Status != "approved-for-referral" || order.ReferralApprovedBy is null)
        {
            return new ReferralCreateResult(null, "An independent approval is required before referring this work order.");
        }

        var referral = new Referral(Guid.NewGuid().ToString("N"), id, input.ProviderName.Trim(),
            input.ReferenceSuffix!.Trim().ToUpperInvariant(), actor.Id, DateTimeOffset.UtcNow);
        data.Referrals.Add(referral);
        data.WorkOrders[index] = order with { Status = "referred", UpdatedAt = DateTimeOffset.UtcNow };
        AddAudit(data, "work-order.referred", "referral", referral.Id, actor);
        return new ReferralCreateResult(referral, null);
    });
    if (result.Error is not null)
    {
        return result.Error == "Work order not found." ? Results.NotFound() : Results.Conflict(new { error = result.Error });
    }

    return Results.Created($"/api/referrals/{result.Referral!.Id}", result.Referral);
});

app.MapPost("/api/work-orders/{id}/close", async (CloseInput input, string id, HttpContext context) =>
{
    var actor = CurrentUser(context);
    if (actor.Role is not "administrator" and not "reviewer")
    {
        return Results.Problem("Your account role does not permit this action.", statusCode: 403);
    }

    if (string.IsNullOrWhiteSpace(input.Note) || input.Note.Trim().Length < 5 || input.Note.Trim().Length > 240)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["note"] = ["Enter a 5–240 character closure note."]
        });
    }

    var result = await store.UpdateAsync(data =>
    {
        var index = data.WorkOrders.FindIndex(item => item.Id == id);
        if (index < 0)
        {
            return new WorkOrderActionResult(null, "Work order not found.");
        }

        var current = data.WorkOrders[index];
        if (current.Status != "referred")
        {
            return new WorkOrderActionResult(null, "Only referred work orders can be closed.");
        }

        var next = current with { Status = "closed", ClosureNote = input.Note.Trim(), UpdatedAt = DateTimeOffset.UtcNow };
        data.WorkOrders[index] = next;
        AddAudit(data, "work-order.closed", "work-order", id, actor);
        return new WorkOrderActionResult(next, null);
    });
    if (result.Error is not null)
    {
        return result.Error == "Work order not found." ? Results.NotFound() : Results.Conflict(new { error = result.Error });
    }

    return Results.Ok(result.WorkOrder);
});

app.MapPost("/api/simulate", async (SimulationInput input, HttpContext context) =>
{
    var actor = CurrentUser(context);
    if (actor.Role is not "administrator" and not "technician")
    {
        return Results.Problem("Your account role does not permit this action.", statusCode: 403);
    }

    var result = await store.ReadAsync(data =>
    {
        var vehicle = data.Vehicles.FirstOrDefault(item => item.Id == input.VehicleId);
        var module = data.Modules.FirstOrDefault(item => item.Id == input.ModuleId);
        if (vehicle is null || module is null)
        {
            return null;
        }

        var status = !module.IsProtected
            ? "not-protected"
            : module.BoundVehicleId == vehicle.Id
                ? "identity-match"
                : "restricted-mode";
        return new SimulationResult(status, vehicle.Label, module.Name,
            status switch
            {
                "identity-match" => "Demo only: the simulated module identity matches this vehicle.",
                "not-protected" => "Demo only: this module is marked as not using component protection.",
                _ => "Demo only: the simulated identity does not match; the module would enter restricted mode."
            },
            status == "restricted-mode" ? ["Some simulated convenience functions may be unavailable."] : []);
    });
    return result is null ? Results.NotFound() : Results.Ok(result);
});

app.MapGet("/api/health", () =>
    Results.Ok(new { status = "offline", vehicleInterface = false, oemConnection = false }));

app.Run();

void CreateSession(UserAccount user, HttpContext context)
{
    var sessionId = NewToken();
    var expiresAt = DateTimeOffset.UtcNow.AddHours(8);
    sessions[sessionId] = new SessionInfo(user.Id, expiresAt);
    context.Response.Cookies.Append("tufix-session", sessionId, new CookieOptions
    {
        HttpOnly = true,
        SameSite = SameSiteMode.Strict,
        Secure = context.Request.IsHttps,
        Path = "/",
        Expires = expiresAt
    });
}

static string NewToken() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
    .TrimEnd('=').Replace('+', '-').Replace('/', '_');

static bool FixedEquals(string? left, string right)
{
    var supplied = Encoding.UTF8.GetBytes(left ?? "");
    var expected = Encoding.UTF8.GetBytes(right);
    return supplied.Length == expected.Length && CryptographicOperations.FixedTimeEquals(supplied, expected);
}

static UserAccount CreateUser(string username, string password, string role)
{
    return CreateUserWithId(Guid.NewGuid().ToString("N"), username, password, role, DateTimeOffset.UtcNow);
}

static UserAccount CreateUserWithId(string id, string username, string password, string role, DateTimeOffset createdAt)
{
    var salt = RandomNumberGenerator.GetBytes(16);
    var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, 310_000, HashAlgorithmName.SHA256, 32);
    return new UserAccount(id, username, role, Convert.ToBase64String(salt),
        Convert.ToBase64String(hash), true, createdAt);
}

static bool VerifyPassword(string? password, UserAccount user)
{
    if (string.IsNullOrEmpty(password) || password.Length > 128)
    {
        return false;
    }

    try
    {
        var salt = Convert.FromBase64String(user.PasswordSalt);
        var expected = Convert.FromBase64String(user.PasswordHash);
        var actual = Rfc2898DeriveBytes.Pbkdf2(password, salt, 310_000, HashAlgorithmName.SHA256, expected.Length);
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }
    catch (FormatException)
    {
        return false;
    }
}

static bool IsValidUsername(string? username) =>
    username is not null && Regex.IsMatch(username.Trim(), "^[A-Za-z0-9._-]{3,32}$");

static bool IsValidPassword(string? password) => password is { Length: >= 14 and <= 128 };

static bool IsVinSuffix(string? value) =>
    value is not null && Regex.IsMatch(value.Trim(), "^[A-HJ-NPR-Z0-9]{4}$", RegexOptions.IgnoreCase);

static bool IsFourCharacterSuffix(string? value) =>
    value is not null && Regex.IsMatch(value.Trim(), "^[A-Z0-9]{4}$", RegexOptions.IgnoreCase);

static bool CanManageRecords(UserAccount user) =>
    user.Role is "administrator" or "technician";

static UserAccount CurrentUser(HttpContext context) =>
    (UserAccount)context.Items["user"]!;

static void AddTextError(IDictionary<string, string[]> errors, string field, string? value, int minimum, int maximum)
{
    if (string.IsNullOrWhiteSpace(value) || value.Trim().Length < minimum || value.Trim().Length > maximum)
    {
        errors[field] = [$"Enter between {minimum} and {maximum} characters."];
    }
}

static void AddAudit(AppData data, string action, string entityType, string entityId, UserAccount actor)
{
    data.AuditEvents.Add(new AuditEvent(Guid.NewGuid().ToString("N"), DateTimeOffset.UtcNow,
        action, entityType, entityId, actor.Id, actor.Username));
    if (data.AuditEvents.Count > 2000)
    {
        data.AuditEvents.RemoveRange(0, data.AuditEvents.Count - 2000);
    }
}

sealed record SessionInfo(string UserId, DateTimeOffset ExpiresAt);
sealed record LoginFailure(int Count, DateTimeOffset LockedUntil);
sealed record BootstrapInput(string? SetupCode, string? Username, string? Password);
sealed record LoginInput(string? Username, string? Password);
sealed record PasswordChangeInput(string? CurrentPassword, string? NewPassword);
sealed record UserInput(string? Username, string? Password, string? Role);
sealed record UserUpdateInput(string? Role, bool IsActive);
sealed record VehicleInput(string? Label, string? VinSuffix, string? Make, string? Model, int Year);
sealed record ModuleInput(string? Name, string? Category, string? SerialSuffix, string? BoundVehicleId, bool IsProtected);
sealed record WorkOrderInput(string? VehicleId, string? ModuleId, string? Summary);
sealed record WorkOrderStatusInput(string? Status);
sealed record CompatibilityInput(bool Compatible, string? Note);
sealed record OwnershipInput(
    string? DocumentType,
    string? ReferenceSuffix,
    bool RegistrationSeen,
    bool IdentityMatched,
    bool AuthorityConfirmed,
    string? Note);
sealed record OwnershipReviewInput(bool RecheckedEvidence, string? Decision, string? Note);
sealed record ApprovalInput(string? Note);
sealed record ReferralInput(string? ProviderName, string? ReferenceSuffix);
sealed record CloseInput(string? Note);
sealed record SimulationInput(string? VehicleId, string? ModuleId);
sealed record Vehicle(
    string Id, string Label, string VinSuffix, string Make, string Model,
    int Year, DateTimeOffset CreatedAt, string CreatedBy);
sealed record ProtectedModule(
    string Id, string Name, string Category, string SerialSuffix,
    string? BoundVehicleId, bool IsProtected, DateTimeOffset CreatedAt, string CreatedBy);
sealed record WorkOrder(
    string Id,
    string VehicleId,
    string ModuleId,
    string Summary,
    string Status,
    string CompatibilityStatus,
    string? CompatibilityNote,
    string? CompatibilityReviewedBy,
    string? OwnershipCaseId,
    string? OwnershipReviewedBy,
    string? ReferralApprovedBy,
    string? ReferralApprovalNote,
    string? ClosureNote,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    string CreatedBy);
sealed record OwnershipCase(
    string Id,
    string WorkOrderId,
    string VehicleId,
    string DocumentType,
    string ReferenceSuffix,
    bool RegistrationSeen,
    bool IdentityMatched,
    bool AuthorityConfirmed,
    string Note,
    string Status,
    string SubmittedBy,
    string? ReviewedBy,
    string? ReviewNote,
    DateTimeOffset? ReviewedAt,
    DateTimeOffset CreatedAt);
sealed record Referral(
    string Id, string WorkOrderId, string ProviderName, string ReferenceSuffix,
    string CreatedBy, DateTimeOffset CreatedAt);
sealed record AuditEvent(
    string Id, DateTimeOffset CreatedAt, string Action, string EntityType,
    string EntityId, string ActorId, string ActorUsername);
sealed record UserAccount(
    string Id, string Username, string Role, string PasswordSalt,
    string PasswordHash, bool IsActive, DateTimeOffset CreatedAt);
sealed record PublicUser(
    string Id, string Username, string Role, bool IsActive, DateTimeOffset CreatedAt)
{
    public static PublicUser From(UserAccount user) =>
        new(user.Id, user.Username, user.Role, user.IsActive, user.CreatedAt);
}
sealed record StateResponse(
    Vehicle[] Vehicles,
    ProtectedModule[] Modules,
    WorkOrder[] WorkOrders,
    OwnershipCase[] OwnershipCases,
    Referral[] Referrals,
    PublicUser[] Users,
    AuditEvent[] AuditEvents,
    PublicUser CurrentUser);
sealed record SimulationResult(string Status, string VehicleLabel, string ModuleName, string Message, string[] SimulatedEffects);
sealed record UserUpdateResult(UserAccount? User, string? Error);
sealed record WorkOrderActionResult(WorkOrder? WorkOrder, string? Error);
sealed record OwnershipCreateResult(OwnershipCase? Case, string? Error);
sealed record OwnershipReviewResult(OwnershipCase? Case, string? Error);
sealed record ReferralCreateResult(Referral? Referral, string? Error);

sealed class AppData
{
    public List<Vehicle> Vehicles { get; set; } = [];
    public List<ProtectedModule> Modules { get; set; } = [];
    public List<WorkOrder> WorkOrders { get; set; } = [];
    public List<OwnershipCase> OwnershipCases { get; set; } = [];
    public List<Referral> Referrals { get; set; } = [];
    public List<UserAccount> Users { get; set; } = [];
    public List<AuditEvent> AuditEvents { get; set; } = [];
}

sealed class JsonStore
{
    private readonly string _path;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly JsonSerializerOptions _options = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private AppData _data;

    private JsonStore(string path, AppData data)
    {
        _path = path;
        _data = data;
    }

    public static async Task<JsonStore> OpenAsync(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (!File.Exists(path))
        {
            return new JsonStore(path, new AppData());
        }

        await using var stream = File.OpenRead(path);
        var data = await JsonSerializer.DeserializeAsync<AppData>(stream, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        if (data is null)
        {
            throw new InvalidDataException("The local data file is empty or invalid.");
        }

        data.Vehicles ??= [];
        data.Modules ??= [];
        data.WorkOrders ??= [];
        data.OwnershipCases ??= [];
        data.Referrals ??= [];
        data.Users ??= [];
        data.AuditEvents ??= [];
        return new JsonStore(path, data);
    }

    public async Task<T> ReadAsync<T>(Func<AppData, T> read)
    {
        await _gate.WaitAsync();
        try
        {
            return read(_data);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<T> UpdateAsync<T>(Func<AppData, T> update)
    {
        await _gate.WaitAsync();
        try
        {
            var candidate = new AppData
            {
                Vehicles = [.. _data.Vehicles],
                Modules = [.. _data.Modules],
                WorkOrders = [.. _data.WorkOrders],
                OwnershipCases = [.. _data.OwnershipCases],
                Referrals = [.. _data.Referrals],
                Users = [.. _data.Users],
                AuditEvents = [.. _data.AuditEvents]
            };
            var result = update(candidate);
            var temporaryPath = _path + ".tmp";
            await using (var stream = File.Create(temporaryPath))
            {
                await JsonSerializer.SerializeAsync(stream, candidate, _options);
                await stream.FlushAsync();
            }

            File.Move(temporaryPath, _path, true);
            _data = candidate;
            return result;
        }
        finally
        {
            _gate.Release();
        }
    }
}
