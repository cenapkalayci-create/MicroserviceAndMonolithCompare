namespace MikroTez.Contracts.Dtos;

public record GunlukIstatistikDto(DateTime Tarih, int Toplam);

public record TerminalIstatistikDto(int? TerminalNo, int Toplam);
