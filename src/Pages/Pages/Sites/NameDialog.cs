using Base.Ui;

namespace Pages.Sites;

/// <summary>The dialog with the one field of a site's name, shared by the page of a new site and the page that renames one (DIALOG-01).</summary>
internal static class NameDialog
{
    /// <summary>After a name that is not allowed: the name that would be (P-13). Nothing when the name was fine, or when nothing usable is left of it.</summary>
    private static IComponent Suggestion(FormState state) =>
        state.Error("name") == "name_invalid" && SiteNames.Suggest(state.Value("name")) is { Length: > 0 } suggested
            ? new El(Tag.P, new Say("sites.name_suggest", ("name", suggested))).Class("muted")
            : new El(Tag.Div);

    public static DialogCard Of(string titleKey, string action, string closeHref, FormState state, string saveKey, string name)
    {
        const string id = "dialog-form";
        return new DialogCard(titleKey, closeHref,
            [new Form(action,
                new FormControl("name", "sites.field.name", state, maxLength: 40, start: name).Required().Raw().Hints("off").Hint("sites.field.name_hint"),
                Suggestion(state)) { Id = id }],
            [],
            [new LinkButton(closeHref, "common.cancel", ButtonKind.Quiet) { IconName = Ic.X }, new Button(saveKey, ButtonKind.Primary) { FormId = id, IconName = Ic.Check }]);
    }
}
