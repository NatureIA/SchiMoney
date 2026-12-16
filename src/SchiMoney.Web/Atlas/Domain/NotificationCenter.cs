namespace Atlas.Domain;

// Per-user notification records. They are separate from financial entries and
// remain in the in-app history even if a browser push is blocked or unavailable.
public sealed class AtlasUserNotification {
    public long Id { get; set; }
    public string UserId { get; set; } = "";
    public string DedupeKey { get; set; } = "";
    public string Kind { get; set; } = "";
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";
    public string Url { get; set; } = "/Home";
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? ReadAtUtc { get; set; }
}

// Absence of a row is intentional and means the safe defaults below.
public sealed class AtlasNotificationPreference {
    public string UserId { get; set; } = "";
    public bool ExpenseOverdue { get; set; } = true;
    public bool ExpenseToday { get; set; } = true;
    public bool ExpenseUpcoming { get; set; } = true;
    public bool ExpenseUndated { get; set; } = true;
    public bool RevenuePending { get; set; } = true;
    public bool PushEnabled { get; set; } = true;
}

public sealed class AtlasNotificationPreferencesInput {
    public bool ExpenseOverdue { get; set; }
    public bool ExpenseToday { get; set; }
    public bool ExpenseUpcoming { get; set; }
    public bool ExpenseUndated { get; set; }
    public bool RevenuePending { get; set; }
    public bool PushEnabled { get; set; }
}

public sealed class AtlasNotificationCenterVm {
    public List<AtlasUserNotification> Items { get; set; } = [];
    public AtlasNotificationPreference Preferences { get; set; } = new();
    public List<PushDeviceSubscription> Devices { get; set; } = [];
    public int Unread { get; set; }
    public int Page { get; set; } = 1;
    public int TotalPages { get; set; } = 1;
    public bool PushConfigured { get; set; }
}
