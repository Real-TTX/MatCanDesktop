using System.Net;
using System.Net.Sockets;
using MatCan.Logic;

namespace MatCanDesktop.Core.Server;

/// <summary>The address of a MatCan server as a person types or pastes it. It is https; http only inside the person's own network, because the key of this computer goes with every call.</summary>
public static class ServerAddress
{
    /// <summary>"matcan.example.com", a copied link of a design: what counts is where the server is. Throws a <see cref="BizException"/> when it is none.</summary>
    public static Uri Parse(string? typed)
    {
        var text = typed?.Trim() ?? "";
        if (text.Length == 0) throw new BizException(T("Gib die Adresse deines Servers ein.", "Enter the address of your server."));
        if (!Uri.TryCreate(text.Contains("://", StringComparison.Ordinal) ? text : "https://" + text, UriKind.Absolute, out var uri) || uri.Host.Length == 0 || uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)
            throw new BizException(T("Das ist keine Adresse eines Servers.", "That is not the address of a server."));
        if (uri.Scheme == Uri.UriSchemeHttp && !IsOwnNetwork(uri)) throw new BizException(T("Diese Adresse braucht https.", "This address needs https."));
        return new Uri(uri.GetComponents(UriComponents.SchemeAndServer, UriFormat.UriEscaped));
    }

    /// <summary>"matcan.example.com", with the port when it has one of its own.</summary>
    public static string NameOf(Uri address) => address.Authority;

    /// <summary>This computer and private networks: localhost, *.local, a name without a dot, the private and link-local ranges.</summary>
    private static bool IsOwnNetwork(Uri uri)
    {
        if (!IPAddress.TryParse(uri.Host.Trim('[', ']'), out var address))
            return !uri.Host.Contains('.', StringComparison.Ordinal) || uri.Host.EndsWith(".local", StringComparison.OrdinalIgnoreCase) || uri.Host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase);
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (IPAddress.IsLoopback(address)) return true;
        if (address.AddressFamily == AddressFamily.InterNetworkV6) return address.IsIPv6LinkLocal || address.IsIPv6UniqueLocal;
        return address.GetAddressBytes() is [10, ..] or [172, >= 16 and <= 31, ..] or [192, 168, ..] or [169, 254, ..];
    }
}
