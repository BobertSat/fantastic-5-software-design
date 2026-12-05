namespace EuroGlobe.Investments.MarketData;

// A market data API answered, but not with a usable price or rate (MarketPriceService then falls back, ADR-I003).
public sealed class MarketDataException(string message, Exception? innerException = null) : Exception(message, innerException);
