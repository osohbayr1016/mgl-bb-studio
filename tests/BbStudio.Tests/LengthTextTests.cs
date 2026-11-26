using System.Linq;
using MglBb.Core;

namespace MglBb.Tests
{
    /// <summary>Хувьсах урттай позицийн уртын бичвэр — <see cref="BbLengthText"/>.</summary>
    public static class LengthTextTests
    {
        [Test]
        public static void SingleClass()
        {
            Assert.Eq("10100", BbLengthText.Format(new[] { 10120.0, 10130, 10090 }));
            Assert.Eq("", BbLengthText.Format(new double[0]));
        }

        [Test]
        public static void UniformStepGivesDelta()
        {
            // Ташуу шулуун ирмэг: 8 саваа, урт нь 1290-аар өснө (±15 мм).
            var l = Enumerable.Range(0, 8).Select(i => 3070.0 + 1290 * i + (i % 2 == 0 ? 15 : -15)).ToArray();
            Assert.Eq("3100÷12100 Δ1290", BbLengthText.Format(l));
            // Хоёр ижил олонлог (саваа бүр 2 ширхэг) — ангилал бүрд ижил тоо.
            Assert.Eq("3100÷12100 Δ1290", BbLengthText.Format(l.Concat(l)));
        }

        [Test]
        public static void UnevenFallsBackToRange()
        {
            // Ангилалд өөр өөр тоо (29 ба 5 ширхэг) — алхмаар бичихгүй.
            var l = Enumerable.Repeat(11000.0, 29).Concat(Enumerable.Repeat(11100.0, 5));
            Assert.Eq("11000 … 11100", BbLengthText.Format(l));
            // Нум: алхам жигд биш (77.70 поз 1: 1410, 1310 … 1200).
            Assert.Eq("3100 … 12100", BbLengthText.Format(new[] { 3070.0, 4480, 5790, 7090, 8390, 9700, 10910, 12110 }));
        }
    }
}
