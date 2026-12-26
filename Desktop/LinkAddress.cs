namespace Oonmo;

// 링크 편집과 마우스 안내, 실제 열기에서 같은 주소 규칙을 사용한다.
internal readonly record struct LinkAddress(Uri? Web = null, Uri? Mail = null, string? RelativePath = null, string? Anchor = null)
{
    internal static LinkAddress? Parse(string address)
    {
        if (PlainUrl.WebAddress(address) is { } uri) return new(Web: uri);
        if (PlainUrl.MailAddress(address) is { } mail) return new(Mail: mail);
        if (address.IndexOfAny(['<', '>']) >= 0 || address.Any(char.IsControl)) return null;
        if (address.StartsWith('#') && address.Length > 1)
            return new(Anchor: Uri.UnescapeDataString(address[1..]));

        // 디코딩한 뒤에도 절대 경로, 네트워크 경로와 다른 URI 스킴은 허용하지 않는다.
        if (address.IndexOfAny(['?', '#']) >= 0) return null;
        string path = Uri.UnescapeDataString(address).Replace('\\', '/');
        if (path.StartsWith('/') || path.Contains(':') || path.Any(char.IsControl) ||
            !path.EndsWith(".md", StringComparison.OrdinalIgnoreCase)) return null;
        return new(RelativePath: path);
    }
}
