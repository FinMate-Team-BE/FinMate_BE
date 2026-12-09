using System.Globalization;
using FinMate.Domain.Enums;

namespace FinMate.Backtest.Generation;

/// <summary>Đặc tả 2.0 §11: liên kết trả giả, như <c>RecurringTracker</c> (khoản có người nhận) và người dùng tự đánh dấu (khoản không ghi người nhận).</summary>
public static class PaymentLinks
{
    /// <summary>Xác suất người dùng tự đánh dấu một lần trả của khoản không ghi người nhận, phương án gốc.</summary>
    public const double BaseManualP = 0.5;

    private const int MaxManualLagDays = 3;

    /// <summary>
    /// Mọi liên kết có thể có, kèm số rút <see cref="SynthPaymentLink.Draw"/> của liên kết tay (luồng <c>links.manual.{tên}.{ngày đến hạn}</c>: u rồi độ trễ).
    /// Chỉ khoản có trong chế độ đáp án (không dao động, hằng tháng/tuần), chỉ giao dịch chi/thu còn trong thế giới.
    /// </summary>
    public static IReadOnlyList<SynthPaymentLink> Build(SynthWorld world, ulong rootSeed)
    {
        var byId = world.Transactions.ToDictionary(t => t.Id);
        var links = new List<SynthPaymentLink>();
        foreach (var truth in world.Recurring.Where(r => !r.Volatile && r.Cadence is RecurringCadence.Monthly or RecurringCadence.Weekly))
        {
            foreach (var o in truth.Occurrences)
            {
                if (o.TransactionId is not { } id || !byId.TryGetValue(id, out var t) || t.Type is not (TransactionType.Debit or TransactionType.Credit))
                {
                    continue;
                }

                if (!truth.Keyless)
                {
                    links.Add(new SynthPaymentLink(id, truth.Name, o.Due, t.At, false, 0));
                    continue;
                }

                var r = Rng.ForStream($"{rootSeed}|{world.Persona}|{world.SeedIndex}|links.manual.{truth.Name}.{o.Due.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}");
                var u = r.NextDouble();
                var lag = r.Int(0, MaxManualLagDays);
                links.Add(new SynthPaymentLink(id, truth.Name, o.Due, t.At.AddDays(lag), true, u));
            }
        }

        return links;
    }

    /// <summary>Liên kết tồn tại với xác suất đánh dấu tay <paramref name="manualP"/>: mọi liên kết <c>matched</c>, và liên kết tay có u &lt; p.</summary>
    public static IReadOnlyList<SynthPaymentLink> Effective(IReadOnlyList<SynthPaymentLink> links, double manualP)
        => links.Where(l => !l.Manual || l.Draw < manualP).ToList();
}
