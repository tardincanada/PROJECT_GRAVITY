using System.Globalization;
using UnityEngine;

namespace Gravity
{
    /// <summary>Textos do jogo em português (Brasil) e inglês. Nada de texto em imagens: tudo passa por aqui.</summary>
    public static class Loc
    {
        public const int Pt = 0, En = 1;
        static int _lang = -1;

        public static int Lang
        {
            get
            {
                if (_lang < 0)
                {
                    int def = Application.systemLanguage == SystemLanguage.Portuguese ? Pt : En;
                    _lang = PlayerPrefs.GetInt("gravity.lang", def) == En ? En : Pt;
                }
                return _lang;
            }
            set { _lang = value == En ? En : Pt; PlayerPrefs.SetInt("gravity.lang", _lang); }
        }

        public static CultureInfo Culture => Lang == Pt ? CultureInfo.GetCultureInfo("pt-BR") : CultureInfo.GetCultureInfo("en-US");

        public static string T(string pt, string en) => Lang == Pt ? pt : en;

        public static string F(string format, params object[] args) => string.Format(Culture, format, args);

        /// <summary>Tempo decorrido (entrada em milhões de anos).</summary>
        public static string Time(double myr)
        {
            if (myr < 1000)
            {
                if (Lang == Pt) return myr < 2 ? F("{0:0.0} milhão de anos", myr) : F("{0:0} milhões de anos", myr);
                return myr < 10 ? F("{0:0.0} million years", myr) : F("{0:0} million years", myr);
            }
            double b = myr / 1000.0;
            if (Lang == Pt) return b < 2 ? F("{0:0.00} bilhão de anos", b) : F("{0:0.00} bilhões de anos", b);
            return F("{0:0.00} billion years", b);
        }

        /// <summary>Velocidade do tempo (entrada em milhões de anos por segundo).</summary>
        public static string Speed(double myrPerSec)
        {
            if (myrPerSec < 0.95)
                return Lang == Pt ? F("{0:N0} mil anos por segundo", myrPerSec * 1000) : F("{0:N0} years per second", myrPerSec * 1e6);
            if (Lang == Pt) return myrPerSec < 1.95 ? F("{0:0.#} milhão de anos por segundo", myrPerSec) : F("{0:0.#} milhões de anos por segundo", myrPerSec);
            return F("{0:0.#} million years per second", myrPerSec);
        }

        public static string Count(int n) => F("{0:N0}", n);
    }
}
