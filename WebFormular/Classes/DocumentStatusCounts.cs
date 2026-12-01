namespace WebFormular.Classes
{
    /// <summary>
    /// Anzahl der Anträge pro Status für die Kacheln auf der Startseite.
    /// </summary>
    public record DocumentStatusCounts(int Approved, int Open, int Drafts, int Pending);
}
