using Base.Service;
using Base.Ui;

namespace Pages;

/// <summary>
/// STOPGAP (CODE-07): a button that posts a form and shows the answer in a NEW TAB (<c>target="_blank"</c>), for the preview: the answer is a redirect to the one-time link on the preview host. It belongs in the base: <c>PostButton</c> has no target
/// (the base's own forms always answer in place). It is the same small form as <c>PostButton</c>: a POST with the session's token (SEC-04) and one button, and it works without script.
/// </summary>
public sealed class PreviewButton(string action, string labelKey) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.Form); h.Set(Attr.Method, "post"); h.Set(Attr.Action, action); h.NewTab();
        if (h.FormToken is { } token) { h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, RequestChecks.TokenField); h.Set(Attr.Value, token); }
        new Button(labelKey, ButtonKind.Outline) { IconName = "external" }.Write(ref h);
        h.Close(Tag.Form);
    }
}
