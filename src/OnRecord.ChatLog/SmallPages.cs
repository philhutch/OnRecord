namespace OnRecord.ChatLog;

/// <summary>
/// The pages for someone who isn't signed in or isn't allowed in. They say nothing about the log and load nothing, because
/// every other address of the app needs the sign-in.
/// </summary>
public static class SmallPages
{
    public static Task SignedOutAsync(HttpContext context) =>
        WriteAsync(context, StatusCodes.Status401Unauthorized, "Signed out", "You're signed out of the chat log.", "/", "Sign in");

    public static Task NotListedAsync(HttpContext context) =>
        WriteAsync(context, StatusCodes.Status403Forbidden, "Private page", "This page is private, and the account you signed in with can't open it.",
            SignIn.SwitchAccountPath, "Use another account");

    public static Task SignInFailedAsync(HttpContext context) =>
        WriteAsync(context, StatusCodes.Status400BadRequest, "Sign-in didn't finish", "The sign-in didn't finish. The app's log says why.", "/", "Try again");

    public static Task ErrorAsync(HttpContext context) =>
        WriteAsync(context, StatusCodes.Status500InternalServerError, "Something went wrong", "Something went wrong. The app's log says what.", "/", "Try again");

    private static Task WriteAsync(HttpContext context, int status, string title, string text, string link, string linkText)
    {
        context.Response.StatusCode = status;
        context.Response.ContentType = "text/html; charset=utf-8";
        return context.Response.WriteAsync($"""
            <!DOCTYPE html>
            <html lang="en">
            <head>
            <meta charset="utf-8">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <meta name="color-scheme" content="light dark">
            <title>{title}</title>
            </head>
            <body>
            <h1>{title}</h1>
            <p>{text}</p>
            <p><a href="{link}">{linkText}</a></p>
            </body>
            </html>
            """, context.RequestAborted);
    }
}
