namespace PrivateChat.Api.Configuration;

public class PrivateChatOptions
{
    public const string SectionName = "PrivateChat";

    public string User1 { get; set; } = "8465032201";
    public string User2 { get; set; } = "9490022467";
    public int MaxMessageLength { get; set; } = 2000;
    public string ConversationId => $"{User1}_{User2}";
}

public class FcmOptions
{
    public const string SectionName = "Fcm";

    /// <summary>
    /// Absolute path to Firebase service account JSON. Leave empty to disable push.
    /// </summary>
    public string ServiceAccountPath { get; set; } = string.Empty;

    public string ProjectId { get; set; } = string.Empty;
    public bool Enabled { get; set; } = false;
}
