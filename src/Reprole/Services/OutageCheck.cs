namespace Reprole.Services;

public enum ConnectionState { Ok, RobloxDown, InternetDown }

/// <summary>
/// Tells whether Roblox's servers are answering, and if not, whether the internet works at all.
/// Roblox has no public status feed, so this asks two of its own servers directly; any answer
/// (even an error page) means they're up. Nothing about your accounts is sent.
/// </summary>
public static class OutageCheck
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };

    private static readonly string[] RobloxUrls =
    {
        "https://users.roblox.com/v1/users/1",
        "https://apis.roblox.com/universes/v1/places/1818/universe",
    };

    // Windows' own internet check, and a common one as a second opinion.
    private static readonly string[] InternetUrls =
    {
        "http://www.msftconnecttest.com/connecttest.txt",
        "https://www.google.com/generate_204",
    };

    public static async Task<ConnectionState> CheckAsync()
    {
        if (await AnyAnswersAsync(RobloxUrls)) return ConnectionState.Ok;
        return await AnyAnswersAsync(InternetUrls) ? ConnectionState.RobloxDown : ConnectionState.InternetDown;
    }

    private static async Task<bool> AnyAnswersAsync(string[] urls)
    {
        var results = await Task.WhenAll(urls.Select(AnswersAsync));
        return results.Any(ok => ok);
    }

    private static async Task<bool> AnswersAsync(string url)
    {
        try
        {
            using var res = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
            return (int)res.StatusCode < 500; // 5xx: the server is there but broken
        }
        catch (Exception)
        {
            return false; // no answer
        }
    }
}
