// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

namespace Aftory.Shop;

/// <summary>The price list the owner set (docs/79 §3a), in grosze net. A test compares it with the document; the site has its own copy.</summary>
internal static class Plans
{
    public static readonly IReadOnlyDictionary<int, int> Monthly = new Dictionary<int, int> { [50] = 299_00, [200] = 799_00, [1000] = 1999_00 };

    /// <summary>A year costs twelve months less 20%.</summary>
    public static int Net(int installations, bool yearly) => yearly ? Monthly[installations] * 12 / 10 * 8 : Monthly[installations];

    /// <summary>VAT in grosze, rounded half up.</summary>
    public static int Vat(int net, int percent) => ((net * percent) + 50) / 100;
}
