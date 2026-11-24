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
    /// <summary>Gate-ийн шатны үйлдлүүд — элементээр салгасан (хэрэглэгч 2026-11-24).  <see cref="GateOps.Run"/>-аас дуудна.</summary>
    internal static partial class GateOps
    {
        /// <summary>Энэ элементийн үйлдэл биш бол <see cref="NotMine"/>; дууссан бол null (Run үргэлжилнэ); эрт буцаах бол тэр мөр.</summary>
        static string RunStair(UIApplication app, Document doc, string op, string rest, string outDir, Dictionary<string, string> kv, StringBuilder sb)
        {
            switch (op)
            {
                case "stairprobe":
                    sb.Append(GateSlab.StairProbe(doc, kv));
                    break;
                case "stairstudy":
                    sb.Append(GateStair.Study(doc, kv));
                    break;
                case "stairfollow":
                    sb.Append(GateStair.Follow(app, doc, kv));
                    break;
                case "stairshow":
                    app.ActiveUIDocument.ActiveView = (View)doc.GetElement(new ElementId(long.Parse(kv["view"])));
                    sb.AppendLine("active " + app.ActiveUIDocument.ActiveView.Name);
                    break;
                case "stairmk":
                    sb.Append(GateStair.Make(doc, kv));
                    break;
                case "stairmv":
                    sb.Append(GateStair.Move(doc, kv));
                    break;
                case "stairfollowers":
                    sb.Append(GateStair.FollowerList(doc, kv));
                    break;
                case "stairsynth":
                    sb.Append(GateStair.Synth(doc, kv));
                    break;
                case "stairfaces":
                    sb.Append(GateStair.Faces(doc, kv));
                    break;
                case "stairlinks":
                    sb.Append(GateStair.Links(doc, kv));
                    break;
                case "stairbuild":
                    sb.Append(GateStair.Build(doc, kv));
                    break;
                default:
                    return NotMine;
            }
            return null;
        }
    }
}
