using Base.Ui;

namespace Pages.Sites;

/// <summary>The dialog with the one field of a site's name, shared by the page of a new site and the page that renames one (DIALOG-01).</summary>
internal static class NameDialog
{
    public static DialogCard Of(string titleKey, string action, string closeHref, FormState state, string saveKey, string name)
    {
        const string id = "dialog-form";
        return new DialogCard(titleKey, closeHref,
            [new Form(action,
                new FormControl("name", "sites.field.name", state, maxLength: 40, start: name).Required().Raw().Hints("off").Hint("sites.field.name_hint")) { Id = id }],
            [],
            [new LinkButton(closeHref, "common.cancel", ButtonKind.Quiet) { IconName = Ic.X }, new Button(saveKey, ButtonKind.Primary) { FormId = id, IconName = Ic.Check }]);
    }
}
