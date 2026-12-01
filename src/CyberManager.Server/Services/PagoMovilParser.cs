using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using CyberManager.Shared.Dtos;

namespace CyberManager.Server.Services;

/// <summary>
/// Interpreta los avisos de crédito de Pago Móvil que llegan por SMS o correo.
/// No se conecta al banco: solo extrae referencia, monto, teléfono, banco y fecha
/// del texto que el comercio reenvía al servidor.
/// </summary>
public static class PagoMovilParser
{
    // "Bs. 1.234,56", "Monto: 1.234,56", "por Bs 1500,00"
    private static readonly Regex AmountBeforeCurrency = new(
        @"(?:bs\.?|ves|monto(?:\s*(?:de|por|:))?)\s*([0-9][0-9.,]*)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    // "1.234,56 Bs", "1500,00 VES"
    private static readonly Regex AmountAfterCurrency = new(
        @"([0-9][0-9.,]*)\s*(?:bs\.?|ves)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex ReferenceRegex = new(
        @"(?:referencia|n[úu]mero\s+de\s+referencia|nro\.?\s*(?:de\s+)?ref(?:erencia)?|ref\.?)\s*[:#.\-]?\s*([A-Za-z0-9][A-Za-z0-9\-]{3,24})",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex PhoneRegex = new(
        @"(?:\+?58[\s\-]?)?(0?4(?:12|14|16|24|26)[\s\-]?\d{3}[\s\-]?\d{2}[\s\-]?\d{2})",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex DateRegex = new(
        @"\b(\d{1,2})[/-](\d{1,2})[/-](\d{2,4})(?:[ T,]+(\d{1,2}):(\d{2})(?::(\d{2}))?)?",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex BareReferenceRegex = new(
        @"\b(\d{6,12})\b",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly string[] KnownBanks =
    {
        "Banesco Banco Universal", "Banco Nacional de Crédito", "Banco Occidental de Descuento",
        "Banco Venezolano de Crédito", "Banco Agrícola de Venezuela", "BFC Banco Fondo Común",
        "Banco de Venezuela", "BBVA Provincial", "Banco del Tesoro", "Banco Bicentenario",
        "Banco Exterior", "Banco Mercantil", "Banco Bancaribe", "Banco Sofitasa",
        "Banco Banplus", "Banco Bancamiga", "Banco Fondo Común", "Banco Activo",
        "Banco Plaza", "Banco Mi Banco", "Banesco", "Mercantil", "Bancaribe",
        "Provincial", "Bancamiga", "Banplus", "Bicentenario", "Sofitasa", "BNC", "BOD"
    };

    private static readonly string[] BankAliases =
    {
        "banesco banco universal", "banco nacional de credito", "banco occidental de descuento",
        "banco venezolano de credito", "banco agricola de venezuela", "bfc banco fondo comun",
        "banco de venezuela", "bbva provincial", "banco del tesoro", "banco bicentenario",
        "banco exterior", "banco mercantil", "banco bancaribe", "banco sofitasa",
        "banco banplus", "banco bancamiga", "banco fondo comun", "banco activo",
        "banco plaza", "banco mi banco", "banesco", "mercantil", "bancaribe",
        "provincial", "bancamiga", "banplus", "bicentenario", "sofitasa", "bnc", "bod"
    };

    /// <summary>Extrae los datos del aviso. Nunca lanza excepciones.</summary>
    public static PagoMovilParseResult Parse(string? text)
    {
        var raw = (text ?? string.Empty).Trim();
        if (raw.Length == 0)
            return new PagoMovilParseResult(false, null, null, null, null, null,
                "El mensaje está vacío.");

        // Se normalizan espacios y se conserva el texto original para la auditoría.
        var compact = Regex.Replace(raw, @"[ \t]+", " ");

        var reference = MatchReference(compact);
        var amount = MatchAmount(compact);
        var phone = MatchPhone(compact);
        var bank = MatchBank(compact);
        var paidUtc = MatchDate(compact);

        if (reference is null && amount is null)
            return new PagoMovilParseResult(false, null, null, phone, bank, paidUtc,
                "No se encontró una referencia ni un monto en el mensaje.");

        return new PagoMovilParseResult(true, reference, amount, phone, bank, paidUtc, null);
    }

    private static string? MatchReference(string text)
    {
        var match = ReferenceRegex.Match(text);
        if (match.Success)
        {
            var value = NormalizeReference(match.Groups[1].Value);
            if (value.Length >= 4) return value;
        }

        // Sin la palabra "referencia" se busca un número aislado de 6 a 12 dígitos
        // que no sea el teléfono del pagador ni parte de una fecha.
        var phone = PhoneRegex.Match(text);
        var phoneDigits = phone.Success
            ? new string(phone.Value.Where(char.IsDigit).ToArray())
            : string.Empty;
        var date = DateRegex.Match(text);

        foreach (Match candidate in BareReferenceRegex.Matches(text))
        {
            var value = candidate.Groups[1].Value;
            if (phoneDigits.Contains(value, StringComparison.Ordinal)) continue;
            if (date.Success && candidate.Index >= date.Index &&
                candidate.Index < date.Index + date.Length) continue;
            if (value.Length is 6 or 7 or 8 or 9 or 10 or 11 or 12)
                return value;
        }

        return null;
    }

    internal static string NormalizeReference(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        var builder = new StringBuilder(value.Length);
        foreach (var c in value.Trim().ToUpperInvariant())
        {
            if (char.IsLetterOrDigit(c)) builder.Append(c);
        }
        return builder.ToString();
    }

    private static decimal? MatchAmount(string text)
    {
        var match = AmountBeforeCurrency.Match(text);
        if (!match.Success) match = AmountAfterCurrency.Match(text);
        if (!match.Success) return null;

        var value = ParseDecimal(match.Groups[1].Value);
        return value is > 0 ? value : null;
    }

    /// <summary>
    /// Acepta formatos venezolanos (1.234,56) y anglosajones (1,234.56).
    /// </summary>
    internal static decimal? ParseDecimal(string raw)
    {
        var value = raw.Trim().TrimEnd('.', ',');
        if (value.Length == 0) return null;

        var lastComma = value.LastIndexOf(',');
        var lastDot = value.LastIndexOf('.');

        string normalized;
        if (lastComma >= 0 && lastDot >= 0)
        {
            // El separador que aparece al final es el decimal.
            if (lastComma > lastDot)
                normalized = value.Replace(".", string.Empty).Replace(',', '.');
            else
                normalized = value.Replace(",", string.Empty);
        }
        else if (lastComma >= 0)
        {
            normalized = value.Replace(",", ".");
        }
        else if (lastDot >= 0)
        {
            var decimals = value.Length - lastDot - 1;
            // "1.500" se interpreta como miles; "1500.00" como decimales.
            normalized = decimals == 3
                ? value.Replace(".", string.Empty)
                : value;
        }
        else
        {
            normalized = value;
        }

        return decimal.TryParse(normalized, NumberStyles.Number, CultureInfo.InvariantCulture,
            out var result) ? result : null;
    }

    private static string? MatchPhone(string text)
    {
        var match = PhoneRegex.Match(text);
        if (!match.Success) return null;

        var digits = new string(match.Groups[1].Value.Where(char.IsDigit).ToArray());
        if (digits.StartsWith("58", StringComparison.Ordinal) && digits.Length == 12)
            digits = "0" + digits[2..];
        if (digits.Length == 10 && digits[0] == '4')
            digits = "0" + digits;
        return digits.Length == 11 ? digits : null;
    }

    private static string? MatchBank(string text)
    {
        var normalized = RemoveAccents(text).ToLowerInvariant();
        for (var i = 0; i < BankAliases.Length; i++)
        {
            if (normalized.Contains(BankAliases[i], StringComparison.Ordinal))
                return KnownBanks[i];
        }
        return null;
    }

    private static DateTime? MatchDate(string text)
    {
        var match = DateRegex.Match(text);
        if (!match.Success) return null;

        if (!int.TryParse(match.Groups[1].Value, out var day) ||
            !int.TryParse(match.Groups[2].Value, out var month) ||
            !int.TryParse(match.Groups[3].Value, out var year))
            return null;

        if (year < 100) year += 2000;
        var hour = 0;
        var minute = 0;
        if (match.Groups[4].Success) int.TryParse(match.Groups[4].Value, out hour);
        if (match.Groups[5].Success) int.TryParse(match.Groups[5].Value, out minute);
        if (hour > 23 || minute > 59 || day is < 1 or > 31 || month is < 1 or > 12)
            return null;

        try
        {
            var local = new DateTime(year, month, day, hour, minute, 0, DateTimeKind.Unspecified);
            // Venezuela usa UTC-4 todo el año.
            return DateTime.SpecifyKind(local.AddHours(4), DateTimeKind.Utc);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    private static string RemoveAccents(string value)
    {
        var normalized = value.Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(normalized.Length);
        foreach (var c in normalized)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                builder.Append(c);
        }
        return builder.ToString().Normalize(NormalizationForm.FormC);
    }
}
