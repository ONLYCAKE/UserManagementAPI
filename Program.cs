using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Collections.Concurrent;
using Microsoft.AspNetCore.Diagnostics;
using UserManagementAPI.Models;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddLogging(); // Ensure logging service is available

var app = builder.Build();

// --- 🪜 Step 5 & 1: Middleware Pipeline Configuration ---

// 1. Error-handling middleware (First)
app.UseExceptionHandler(errorApp =>
{
    errorApp.Run(async context =>
    {
        context.Response.StatusCode = 500;
        context.Response.ContentType = "application/json";
        var exceptionHandlerPathFeature = context.Features.Get<IExceptionHandlerPathFeature>();
        
        await context.Response.WriteAsJsonAsync(new 
        { 
            Error = "Internal Server Error.",
            Message = app.Environment.IsDevelopment() ? exceptionHandlerPathFeature?.Error.Message : "An unexpected error occurred." 
        });
    });
});

// 2. Authentication middleware (Next)
// Simple token-based authentication simulation
app.Use(async (context, next) =>
{
    // Skip auth for Swagger
    if (context.Request.Path.StartsWithSegments("/swagger") || context.Request.Path.StartsWithSegments("/index.html"))
    {
        await next();
        return;
    }

    if (!context.Request.Headers.TryGetValue("X-Api-Token", out var extractedToken) || extractedToken != "TechHiveSecret2026")
    {
        context.Response.StatusCode = 401;
        context.Response.ContentType = "application/json";
        await context.Response.WriteAsJsonAsync(new { Error = "Unauthorized. Invalid or missing token." });
        return;
    }

    await next();
});

// 3. Logging middleware (Last in request chain before endpoints)
app.Use(async (context, next) =>
{
    var logger = context.RequestServices.GetRequiredService<ILogger<Program>>();
    var method = context.Request.Method;
    var path = context.Request.Path;

    logger.LogInformation("Incoming Request: {Method} {Path}", method, path);

    await next();

    var statusCode = context.Response.StatusCode;
    logger.LogInformation("Outgoing Response: {Method} {Path} responded {StatusCode}", method, path, statusCode);
});

app.UseHttpsRedirection();

// --- 🗄️ Storage & Logic ---

var users = new ConcurrentDictionary<int, User>();

// Seed initial data
var initialUsers = new List<User>
{
    new User { Id = 1, Name = "Alice Johnson", Email = "alice@example.com", Role = "Admin" },
    new User { Id = 2, Name = "Bob Smith", Email = "bob@example.com", Role = "User" }
};
foreach (var u in initialUsers) users.TryAdd(u.Id, u);

IResult ValidateUser(User user)
{
    var validationContext = new ValidationContext(user);
    var validationResults = new List<ValidationResult>();
    if (!Validator.TryValidateObject(user, validationContext, validationResults, true))
    {
        return Results.BadRequest(new { Errors = validationResults.Select(r => r.ErrorMessage) });
    }
    return null!;
}

// --- 🌐 Endpoints ---

app.MapGet("/users", () => Results.Ok(users.Values.ToArray()))
.WithName("GetUsers")
.WithOpenApi();

app.MapGet("/users/{id}", (int id) =>
{
    return users.TryGetValue(id, out var user) 
        ? Results.Ok(user) 
        : Results.NotFound(new { Message = $"User {id} not found." });
})
.WithName("GetUserById")
.WithOpenApi();

app.MapPost("/users", (User user) =>
{
    var validationError = ValidateUser(user);
    if (validationError != null) return validationError;

    if (users.Values.Any(u => u.Email.Equals(user.Email, StringComparison.OrdinalIgnoreCase)))
    {
        return Results.Conflict(new { Message = "Email already exists." });
    }

    var newId = users.Count > 0 ? users.Keys.Max() + 1 : 1;
    user.Id = newId;
    
    if (users.TryAdd(newId, user))
    {
        return Results.Created($"/users/{newId}", user);
    }
    return Results.StatusCode(500);
})
.WithName("CreateUser")
.WithOpenApi();

app.MapPut("/users/{id}", (int id, User updatedUser) =>
{
    var validationError = ValidateUser(updatedUser);
    if (validationError != null) return validationError;

    if (!users.ContainsKey(id)) return Results.NotFound(new { Message = $"User {id} not found." });

    updatedUser.Id = id;
    users[id] = updatedUser;

    return Results.NoContent();
})
.WithName("UpdateUser")
.WithOpenApi();

app.MapDelete("/users/{id}", (int id) =>
{
    if (users.TryRemove(id, out var removedUser))
    {
        return Results.Ok(removedUser);
    }
    return Results.NotFound(new { Message = $"User {id} not found." });
})
.WithName("DeleteUser")
.WithOpenApi();

// Endpoint to trigger a test exception for middleware verification
app.MapGet("/error-test", () => { throw new Exception("This is a simulated crash for middleware testing."); });

app.Run();
