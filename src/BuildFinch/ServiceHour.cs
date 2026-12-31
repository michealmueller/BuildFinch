namespace BuildFinch;

record MaintenanceWindow(TimeOnly Start, TimeOnly End)
{
    public bool Contains(TimeOnly time) => time.IsBetween(Start, End);
}

// At most 720 UTC hours per service. Keep the existing 60 detailed readings separately.
record ServiceHour(long Hour, int Count, int Success, int Responses, long TotalMs)
{
    public static long Index(DateTimeOffset at) => at.UtcTicks / TimeSpan.TicksPerHour;

    public static ServiceHour[] Add(ServiceHour[] hours, ServiceReading reading)
    {
        long key = Index(reading.At);
        var old = hours.FirstOrDefault(h => h.Hour == key) ?? new(key, 0, 0, 0, 0);
        bool responded = reading.Status.HasValue;
        var next = new ServiceHour(key, old.Count + 1, old.Success + (reading.Up ? 1 : 0),
            old.Responses + (responded ? 1 : 0), old.TotalMs + (responded ? reading.Milliseconds : 0));
        // A clock correction can put the next reading before an existing bucket.
        if (hours.Length > 0 && key < hours[^1].Hour)
        {
            long cutoff = hours[^1].Hour - 720;
            if (key <= cutoff) return hours;
            return hours.Where(h => h.Hour > cutoff && h.Hour != key).Append(next).OrderBy(h => h.Hour).ToArray();
        }
        return [.. hours.Where(h => h.Hour > key - 720 && h.Hour < key), next];
    }

    public static ServiceHour[] FromHistory(ServiceReading[] readings) =>
        readings.OrderBy(r => r.At).Aggregate(Array.Empty<ServiceHour>(), Add);

    public static ServiceHour[] Period(ServiceHour[] hours, DateTimeOffset at, int length)
    {
        long now = Index(at);
        return hours.Where(h => h.Hour > now - length && h.Hour <= now).ToArray();
    }
}
