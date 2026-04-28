namespace MikroTez.Contracts.Dtos;

public record GecisKayitDto(
    int SiraNo,
    int? PersonelID,
    int? TerminalNo,
    DateTime? Tarih,
    string? GecisTip,
    DateTime? KayitTar,
    string? Saat,
    string? CardID,
    string? TcNo);
