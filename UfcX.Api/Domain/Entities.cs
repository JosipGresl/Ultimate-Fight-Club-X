namespace UfcX.Api.Domain;

public class Club
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }

    public ClubSettings? Settings { get; set; }
}

public class ClubSettings
{
    public long ClubId { get; set; }
    public string Timezone { get; set; } = "Europe/Zagreb";
    public string Currency { get; set; } = "EUR";
    public short MedicalValidityMonths { get; set; } = 12;
    public short[] MembershipReminderDays { get; set; } = [7, 1];
    public short[] MedicalReminderDays { get; set; } = [30, 7];

    public Club Club { get; set; } = null!;
}

public class Sport
{
    public long Id { get; set; }
    public long ClubId { get; set; }
    public string Name { get; set; } = "";
    public bool IsActive { get; set; } = true;

    public Club Club { get; set; } = null!;
    public List<TrainingGroup> Groups { get; set; } = new();
}

public class TrainingGroup
{
    public long Id { get; set; }
    public long ClubId { get; set; }
    public long SportId { get; set; }
    public string Name { get; set; } = "";
    public bool IsActive { get; set; } = true;

    public Sport Sport { get; set; } = null!;
}

public class Member
{
    public long Id { get; set; }
    public long ClubId { get; set; }
    public string FullName { get; set; } = "";
    public string? Oib { get; set; }
    public DateOnly? DateOfBirth { get; set; }
    public DateOnly JoinedOn { get; set; }
    public DateOnly? LeftOn { get; set; }
    public string? MembershipCategory { get; set; }
    public DateTimeOffset? AnonymizedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }

    public Club Club { get; set; } = null!;
    public List<GroupMembership> GroupMemberships { get; set; } = new();
}

public class GroupMembership
{
    public long Id { get; set; }
    public long ClubId { get; set; }
    public long GroupId { get; set; }
    public long MemberId { get; set; }
    public DateOnly JoinedOn { get; set; }
    public DateOnly? LeftOn { get; set; }

    public TrainingGroup Group { get; set; } = null!;
    public Member Member { get; set; } = null!;
}