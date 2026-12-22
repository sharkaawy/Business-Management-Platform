namespace Bmp.Standalone;

/// <summary>Fixed lists the HR pages offer: nationalities and the days of the week.</summary>
public static class HrLists
{
    public static IReadOnlyList<(string Code, string English, string Arabic)> Nationalities { get; } =
    [
        ("OM", "Omani", "عُماني"), ("EG", "Egyptian", "مصري"), ("IN", "Indian", "هندي"), ("PK", "Pakistani", "باكستاني"), ("BD", "Bangladeshi", "بنغلاديشي"),
        ("PH", "Filipino", "فلبيني"), ("LK", "Sri Lankan", "سريلانكي"), ("NP", "Nepalese", "نيبالي"), ("YE", "Yemeni", "يمني"), ("SD", "Sudanese", "سوداني"),
        ("JO", "Jordanian", "أردني"), ("SY", "Syrian", "سوري"), ("LB", "Lebanese", "لبناني"), ("PS", "Palestinian", "فلسطيني"), ("IQ", "Iraqi", "عراقي"),
        ("SA", "Saudi", "سعودي"), ("AE", "Emirati", "إماراتي"), ("KW", "Kuwaiti", "كويتي"), ("QA", "Qatari", "قطري"), ("BH", "Bahraini", "بحريني"),
        ("MA", "Moroccan", "مغربي"), ("TN", "Tunisian", "تونسي"), ("DZ", "Algerian", "جزائري"), ("ID", "Indonesian", "إندونيسي"), ("KE", "Kenyan", "كيني"),
        ("ET", "Ethiopian", "إثيوبي"), ("UG", "Ugandan", "أوغندي"), ("GB", "British", "بريطاني"), ("US", "American", "أمريكي"),
    ];

    /// <summary>The days a week is made of, in the order of the weekend picker (Saturday first, as the work week in the Gulf reads).</summary>
    public static IReadOnlyList<DayOfWeek> WeekDays { get; } =
    [
        DayOfWeek.Saturday, DayOfWeek.Sunday, DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday,
    ];
}
