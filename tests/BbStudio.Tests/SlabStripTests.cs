using System;
using System.Collections.Generic;
using System.Linq;
using MglBb.Core;
namespace MglBb.Tests
{
    /// <summary>GATEWAY C 17.90 ташуу нарийн зурвас (2026-11-24): параллелограмм X олонлог хаягдаж 7 м-т X саваа байгаагүй.</summary>
    public static class SlabStripTests
    {
        [Test]
        public static void ShearedStripKeepsCrossBars()
        {
            var p = new BbSlabInput();
            p.Loops.Add(new List<double[]> { new[] { 71590.0, -33582 }, new[] { 72824.0, -33582 }, new[] { 71627.0, -41112 }, new[] { 68468.0, -22943 }, new[] { 71521.0, -25832 }, new[] { 70242.0, -25832 } });
            Func<double, double, double, double, double, bool, BbSlabSupport> S = (a, b, c, d, w, m) => new BbSlabSupport { X0 = a, Y0 = b, X1 = c, Y1 = d, W = w, Main = m };
            var sup = new List<BbSlabSupport> {
                S(71507,-41882,71507,-49882,500,true), S(62207,-33332,69894,-33332,400,true), S(62207,-26032,68427,-26032,500,true), S(67276,-17549,69997,-33197,500,true),
                S(62207,-41932,71260,-41932,400,true), S(54771,-29707,69485,-29707,300,false), S(56164,-23157,68251,-23157,300,false), S(70046,-33189,71552,-41844,400,true),
                S(62207,-41882,71609,-41882,300,true), S(62207,-33382,69894,-33382,300,true), S(70141,-33440,71609,-41882,300,true), S(71951,-26032,69084,-26032,500,true),
                S(73129,-33382,70333,-33382,400,true), S(71805,-41904,73129,-33577,300,false), S(71916,-25793,68066,-22150,300,false), S(71891,-33562,70613,-26212,300,false),
                S(71131,-39132,64657,-39132,200,true), S(68007,-39132,68007,-41882,200,true), S(69390,-29707,71085,-29707,300,false) };

            var r = BbSlabMeshPlan.Plan(p, sup, 800);
            // Зурвасын дунд хэсэг (y −33.2 … −26.2 м) X саваагаар хучигдсан байх ёстой — доод ба дээд үе.
            foreach (bool top in new[] { false, true })
                for (double y = -33000; y < -26300; y += 200)
                    Assert.True(r.Sets.Any(s => s.Top == top && s.AlongX && y >= s.Lo - 1 && y <= s.Hi + 201), "X саваа алга: y " + y + (top ? " дээд" : " доод"));
        }
    }
}
