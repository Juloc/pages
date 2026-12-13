using Base.Ui;

namespace Pages.Sites;

/// <summary>
/// The meter of the space a site uses, with the real size in words of the person's language: "6 kB of 200 MB" (P-11). The base's meter takes numbers in one unit and says "0 of 200 MB" for a small site, so the text is made here from
/// the base's own size format (<see cref="Format.Bytes"/>) and handed to the meter.
/// </summary>
internal sealed class UsageMeter(long used, long max) : IComponent
{
    public string Tone { get; init; } = "";

    public void Write(ref Html h)
    {
        var spec = h.Texts.Format;
        var of = System.Text.Encoding.UTF8.GetString(h.Texts.Get("files.usage_of"));
        Span<char> a = stackalloc char[Format.BufferSize], b = stackalloc char[Format.BufferSize];
        var text = string.Concat(new string(a[..Format.Bytes(a, used, spec)]), " ", of, " ", new string(b[..Format.Bytes(b, max, spec)]));
        new Meter(used / 1048576.0, max / 1048576.0) { LabelKey = "files.usage", Text = text, Tone = Tone }.Write(ref h);
    }
}
