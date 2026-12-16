namespace Atlas.Domain;

// Separate from Usuarios so logins never load the photo blob.
public sealed class AtlasProfilePhoto {
    public string UserId { get; set; } = "";
    public byte[] Image { get; set; } = [];
    public DateTime UpdatedAtUtc { get; set; }
}
