namespace ExamDuty.Web.ViewModels;

public sealed record CinematicPlaylist(string Poster, string? MobilePoster, string Label, CinematicScene[] Scenes, bool Welcome = false);

public sealed record CinematicScene(string Source, bool Video = false, string? Poster = null);
