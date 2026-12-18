using Windows.Security.Credentials;

namespace Vayron_Desktop;

public static class AppSession
{
    private const string Resource = "VAYRON.Optimizer";
    private const string UserName = "discord-session";
    private static string? _token;

    public static string? Token
    {
        get => _token ?? LoadToken();
        set
        {
            _token = value;
            try
            {
                var vault = new PasswordVault();
                foreach (var credential in vault.FindAllByResource(Resource)) vault.Remove(credential);
                if (!string.IsNullOrWhiteSpace(value)) vault.Add(new PasswordCredential(Resource, UserName, value));
            }
            catch { }
        }
    }

    private static string? LoadToken()
    {
        try
        {
            var credential = new PasswordVault().Retrieve(Resource, UserName);
            credential.RetrievePassword();
            _token = credential.Password;
        }
        catch { }
        return _token;
    }

    public static void SignOut() => Token = null;
}
