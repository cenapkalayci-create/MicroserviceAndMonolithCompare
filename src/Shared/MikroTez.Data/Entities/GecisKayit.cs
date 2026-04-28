namespace MikroTez.Data.Entities;

public class GecisKayit
{
    public int SiraNo { get; set; }
    public int? PersonelID { get; set; }
    public int? TerminalNo { get; set; }
    public DateTime? Tarih { get; set; }
    public string? GecisTip { get; set; }
    public DateTime? KayitTar { get; set; }
    public string? Saat { get; set; }
    public string? CardID { get; set; }
    public string? TcNo { get; set; }
}
