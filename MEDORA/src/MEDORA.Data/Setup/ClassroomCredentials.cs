namespace MEDORA.Data.Setup;

/// <summary>Yalnız yeni, yerel eğitim kurulumu için yayımlanan örnek giriş bilgileri.</summary>
public static class ClassroomCredentials
{
    public const string Administrator = "Medora!Egitim2026";
    public static string Staff(int number) => "Medora!P" + number.ToString("D4", System.Globalization.CultureInfo.InvariantCulture) + "2026";
    public static string Assistant(int doctorId) => "Medora!A" + doctorId.ToString("D4", System.Globalization.CultureInfo.InvariantCulture) + "2026";
}
