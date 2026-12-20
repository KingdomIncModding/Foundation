using System;
using Assets.Source.Player;
using System.Collections.Generic;

namespace KingdomFoundation.Api
{
    internal static class GameCurrencyMap
    {
        private static readonly Currency[] NativeValues = CreateNativeValues();
        private static readonly Dictionary<Currency, GameCurrency> FrameworkValues = CreateFrameworkValues();

        private static Currency[] CreateNativeValues()
        {
            var values = (GameCurrency[])Enum.GetValues(typeof(GameCurrency));
            var result = new Currency[values.Length];
            foreach (var value in values) result[(int)value] = Resolve(value.ToString());
            return result;
        }

        private static Dictionary<Currency, GameCurrency> CreateFrameworkValues()
        {
            var result = new Dictionary<Currency, GameCurrency>();
            for (int i = 0; i < NativeValues.Length; i++) result.Add(NativeValues[i], (GameCurrency)i);
            return result;
        }

        internal static Currency Resolve(GameCurrency currency)
        {
            int index = (int)currency;
            if ((uint)index >= (uint)NativeValues.Length) throw new ArgumentException("Unknown currency identifier.", nameof(currency));
            return NativeValues[index];
        }

        internal static GameCurrency Wrap(Currency currency)
        {
            if (!FrameworkValues.TryGetValue(currency, out var value)) throw new ArgumentException("Unknown currency identifier.", nameof(currency));
            return value;
        }

        internal static Currency Resolve(string id)
        {
            if(!Enum.TryParse<Currency>(id,out var value) || !Enum.IsDefined(typeof(Currency),value)) throw new ArgumentException("Unknown currency identifier.",nameof(id));
            return value;
        }
    }
}
