using System.Globalization;
using System.Text;
using EuroGlobe.Investments.Domain;

namespace EuroGlobe.Investments.Application;

// SCR-24 "Export Tax CSV Statement" (ADR-I011): every buy and sale with the date it ran, as one CSV file a
// spreadsheet opens as it is. The bank doesn't calculate tax; the statement lists what the customer needs for it.
public sealed record InvestmentStatement(string FileName, string Csv)
{
    public const int MinYear = 2000;
    public const int MaxYear = 2100;

    public const string Header = "executed_at_utc,type,source,asset,units,price_eur,amount_eur,card_transaction_id";

    // RFC 4180 lines end with CRLF.
    private const string NewLine = "\r\n";

    // Every stored digit (units have 10 decimals, prices 8) without the database's trailing zeros: 0.000015, not 0.0000150000.
    private const string Exact = "0.##########";

    internal static InvestmentStatement Create(int? year, IEnumerable<InvestmentOrder> orders)
    {
        var csv = new StringBuilder(Header).Append(NewLine);
        foreach (var order in orders)
        {
            // Only fixed values (enum names, symbols, numbers, ids), so no field needs quoting.
            csv.AppendJoin(',',
                    order.ExecutedAt.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
                    order.Side,
                    order.Source,
                    order.AssetSymbol,
                    order.Units.ToString(Exact, CultureInfo.InvariantCulture),
                    order.PriceEur.ToString(Exact, CultureInfo.InvariantCulture),
                    order.AmountEur.ToString("0.00", CultureInfo.InvariantCulture),
                    order.SourceTransactionId?.ToString() ?? "")
                .Append(NewLine);
        }

        var fileName = year is { } y ? $"euroglobe-investments-{y}.csv" : "euroglobe-investments.csv";
        return new InvestmentStatement(fileName, csv.ToString());
    }
}
