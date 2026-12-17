namespace LogseqSync.Core;

public static class MarkerProperties
{
    public const string Task = "tududi-task";
    public const string Comment = "tududi-comment";
    public const string Note = "tududi-note";
    public const string Summary = "tududi-summary";
    public const string Parked = "tududi-parked";
    public static readonly string[] Destinations = [Task, Comment, Note];
}
