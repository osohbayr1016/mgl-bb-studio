using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using MglBb.Core;
using MglBb.RevitSide;

namespace MglBb.Gate
{
    /// <summary>Gate-ийн дамнурууны үйлдлүүд — элементээр салгасан (хэрэглэгч 2026-11-24).  <see cref="GateOps.Run"/>-аас дуудна.</summary>
    internal static partial class GateOps
    {
        /// <summary>Энэ элементийн үйлдэл биш бол <see cref="NotMine"/>; дууссан бол null (Run үргэлжилнэ); эрт буцаах бол тэр мөр.</summary>
        static string RunBeam(UIApplication app, Document doc, string op, string rest, string outDir, Dictionary<string, string> kv, StringBuilder sb)
        {
            switch (op)
            {
                case "longbeams":
                    {
                        // Хамгийн урт дамнурууны гинжүүд (алгаслын тоо, урт) — туршилтад сонгох.
                        int lim = kv.TryGetValue("limit", out string lb) ? int.Parse(lb) : 10;
                        var items = BbBeamRebarGen.Collect(doc, BbBeamRebarGen.AllBeams(doc)).Where(i => i.Skip == null && !i.Aux).ToList();
                        foreach (var it in items.OrderByDescending(i => i.Input.Length).Take(lim))
                            sb.AppendLine("BEAM " + it.Members[0].Id.Value + " key «" + it.Key + "» len " + Math.Round(it.Input.Length) + " spans " + BbBeamRebarPlan.SpanCount(it.Input) +
                                          " b×h " + it.Input.B + "×" + it.Input.H + " members " + it.Members.Count);
                        break;
                    }
                case "beamprobe":
                    sb.Append(GateRaft.BeamProbe(doc, kv));
                    break;
                case "beamprobe2":
                    sb.Append(GateRaft.BeamProbe2(doc, kv));
                    break;
                case "beammark":
                    sb.Append(GateRaft.BeamMark(doc, kv));
                    break;
                case "beamdump":
                    sb.Append(GateRaft.BeamDump(doc, kv));
                    break;
                case "setmarks":
                    sb.Append(GateRaft.SetMarks(doc, kv));
                    break;
                case "beamtags":
                    sb.Append(GateRaft.BeamTags(doc, kv));
                    break;
                case "barlayout":
                    sb.AppendLine(GateBarLayout.Run(doc, kv, outDir));
                    break;
                default:
                    return NotMine;
            }
            return null;
        }
    }
}
