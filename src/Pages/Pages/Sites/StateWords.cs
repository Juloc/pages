using Base.Ui;

namespace Pages.Sites;

/// <summary>What the pages of the states say about one state: by which way it came and how many files it added, changed and removed.</summary>
internal static class StateWords
{
    /// <summary>The text key of the way a change came: the page, the first state, a change outside, or the name of the tool.</summary>
    public static string ViaKey(string via) => via switch
    {
        "page" or "initial" or "outside" or "restore_site_version" or "undo_site_change" or "replace_site_files" or "write_site_file" or "write_site_files" or "move_site_file" or "delete_site_file" => "states.via." + via,
        _ => "states.via.other",
    };

    /// <summary>"Script replaced all files · 2 changed": the way and the counts that are not zero.</summary>
    public sealed class Summary(string via, int added, int changed, int removed) : IComponent
    {
        public void Write(ref Html h)
        {
            h.T(ViaKey(via));
            if (added > 0) { h.Text(" · "); h.Plural("states.added", added); }
            if (changed > 0) { h.Text(" · "); h.Plural("states.changed", changed); }
            if (removed > 0) { h.Text(" · "); h.Plural("states.removed", removed); }
        }
    }
}
