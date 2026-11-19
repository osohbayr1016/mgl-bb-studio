using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using MglBb.Core;

namespace MglBb.RevitSide
{
    /// <summary>Сонгосон арматурт (бүлэгт байгаа ч) үүрэг (<see cref="BbRebarRoles"/>) бичнэ.</summary>
    internal static class BbRebarRoleApply
    {
        /// <summary>Сонголтоос арматур: арматур өөрөө, бүлэг бол түүний арматур гишүүд (дотоод бүлэг ч).</summary>
        public static List<Rebar> Expand(Document doc, IEnumerable<ElementId> ids)
        {
            var res = new Dictionary<long, Rebar>();
            var stack = new Stack<ElementId>(ids);
            var seen = new HashSet<long>();
            while (stack.Count > 0)
            {
                ElementId id = stack.Pop();
                if (!seen.Add(id.Value)) continue;
                Element e = doc.GetElement(id);
                if (e is Rebar r) res[r.Id.Value] = r;
                else if (e is Group g) foreach (ElementId m in g.GetMemberIds()) stack.Push(m);
            }
            return res.Values.ToList();
        }

        /// <summary>
        /// Нээлттэй Transaction дотор: <paramref name="role"/>-ийг <paramref name="paramName"/>-д бичнэ.  Бүлэгт байгаа арматурт параметр «бүлгийн хувилбар бүрд
        /// өөр байж болно» биш бол түүнийг асаана (Revit бүлгийн гишүүний параметрийг өөрөөр бичихийг хориглодог).  Бичсэн тоо.
        /// </summary>
        public static int Apply(Document doc, IList<Rebar> rebars, string role, string paramName, List<string> notes)
        {
            if (rebars.Count == 0) return 0;
            if (paramName == BbRebarRoles.DefaultParam)
            {
                EnsureRoleParam(doc, notes);
                // Төслийн нэгдсэн түүврүүдийн шүүлтүүрийн параметр байвал түүнд ч бичнэ (жишээ нь «ХУЧИЛТЫН АРМАТУРЫН НЭГДСЭН ТҮҮВЭР» = «Хучилт»).
                if (rebars[0].LookupParameter(BbRebarRoles.MirrorParam) != null) Apply(doc, rebars, role, BbRebarRoles.MirrorParam, null);
            }
            if (rebars.Any(r => r.GroupId != ElementId.InvalidElementId)) AllowVaryInGroups(doc, rebars[0], paramName, notes);
            int n = 0, missing = 0, ro = 0, failed = 0;
            foreach (Rebar r in rebars)
            {
                Parameter p = paramName == BbRebarRoles.DefaultParam ? (r.get_Parameter(BbRebarRoles.ParamGuid) ?? r.LookupParameter(paramName)) : r.LookupParameter(paramName);
                if (p == null) { missing++; continue; }
                if (p.StorageType != StorageType.String || (p.IsReadOnly && paramName != BbRebarRoles.DefaultParam)) { ro++; continue; }
                try { if ((p.AsString() ?? "") != role) p.Set(role); n++; }
                catch (Exception ex) { failed++; if (failed == 1) notes?.Add("Бичиж чадсангүй: " + ex.Message.Split((char)10)[0]); }
            }
            if (missing > 0) notes?.Add(missing + " арматурт «" + paramName + "» параметр алга — төсөлд Structural Rebar ангилалд нэмнэ үү.");
            if (ro > 0) notes?.Add(ro + " арматурын «" + paramName + "» зөвхөн уншигдах эсвэл текст биш.");
            return n;
        }

        /// <summary>
        /// «Арматурын үүрэг» параметрийг (тогтмол GUID-тай shared parameter, Structural Rebar, instance, «Construction» бүлэг, бүлгийн гишүүнд тус тусдаа) төсөлд
        /// баталгаажуулна — нээлттэй Transaction дотор.  Түр shared parameter файл ашиглаж, хэрэглэгчийн тохиргоог буцаана.
        /// </summary>
        /// <summary>Зөвхөн gate (шилжилтийн туршилт): 0.2.0.165-ын засагддаг параметрийг (хуучин GUID) үүсгэнэ.</summary>
        internal static void MakeLegacyParam(Document doc)
        {
            var app = doc.Application;
            string old = app.SharedParametersFilename, tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "mgl-bb-legacy-" + Guid.NewGuid().ToString("N") + ".txt");
            try
            {
                System.IO.File.WriteAllText(tmp, "");
                app.SharedParametersFilename = tmp;
                Definition def = app.OpenSharedParameterFile().Groups.Create("MGL ББ").Definitions.Create(new ExternalDefinitionCreationOptions(BbRebarRoles.DefaultParam, SpecTypeId.String.Text) { GUID = BbRebarRoles.OldParamGuid, UserModifiable = true });
                CategorySet cs = app.Create.NewCategorySet();
                cs.Insert(Category.GetCategory(doc, BuiltInCategory.OST_Rebar));
                doc.ParameterBindings.Insert(def, app.Create.NewInstanceBinding(cs), GroupTypeId.Construction);
                SharedParameterElement.Lookup(doc, BbRebarRoles.OldParamGuid)?.GetDefinition()?.SetAllowVaryBetweenGroups(doc, true);
            }
            finally { try { app.SharedParametersFilename = old ?? ""; } catch { } try { System.IO.File.Delete(tmp); } catch { } }
        }

        public static void EnsureRoleParam(Document doc, List<string> notes)
        {
            SharedParameterElement spe = SharedParameterElement.Lookup(doc, BbRebarRoles.ParamGuid);
            // 0.2.0.165-ын засагдах параметр: утгыг уншиж, устгаад засагдахгүй шинээр үүсгэж буцааж бичнэ.
            var carry = new Dictionary<long, string>();
            SharedParameterElement oldSpe = spe == null ? SharedParameterElement.Lookup(doc, BbRebarRoles.OldParamGuid) : null;
            if (oldSpe != null)
            {
                foreach (Rebar r in new FilteredElementCollector(doc).OfClass(typeof(Rebar)).Cast<Rebar>())
                {
                    string v = r.get_Parameter(BbRebarRoles.OldParamGuid)?.AsString();
                    if (!string.IsNullOrEmpty(v)) carry[r.Id.Value] = v;
                }
                try { doc.Delete(oldSpe.Id); notes?.Add("Хуучин (засагддаг) «" + BbRebarRoles.DefaultParam + "» параметрийг засагдахгүй хувилбараар солив, " + carry.Count + " утгыг хадгалав."); }
                catch (Exception ex) { notes?.Add("Хуучин параметрийг сольж чадсангүй: " + ex.Message.Split((char)10)[0]); return; }
            }
            if (spe == null)
            {
                var app = doc.Application;
                string old = app.SharedParametersFilename;
                string tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "mgl-bb-shared-params-" + Guid.NewGuid().ToString("N") + ".txt");
                try
                {
                    System.IO.File.WriteAllText(tmp, "");
                    app.SharedParametersFilename = tmp;
                    DefinitionFile df = app.OpenSharedParameterFile();
                    DefinitionGroup g = df.Groups.Create("MGL ББ");
                    var opt = new ExternalDefinitionCreationOptions(BbRebarRoles.DefaultParam, SpecTypeId.String.Text)
                    {
                        GUID = BbRebarRoles.ParamGuid, Visible = true, UserModifiable = false,
                        Description = "Арматурын үүрэг (суурь, хана, багана, дамнуруу, хучилт …) — MGL ББ Студи «Арматурын үүрэг» товч",
                    };
                    Definition def = g.Definitions.Create(opt);
                    CategorySet cs = app.Create.NewCategorySet();
                    cs.Insert(Category.GetCategory(doc, BuiltInCategory.OST_Rebar));
                    if (!doc.ParameterBindings.Insert(def, app.Create.NewInstanceBinding(cs), GroupTypeId.Construction))
                        doc.ParameterBindings.ReInsert(def, app.Create.NewInstanceBinding(cs), GroupTypeId.Construction);
                    notes?.Add("Төсөлд «" + BbRebarRoles.DefaultParam + "» параметрийг нэмэв (Structural Rebar, Construction хэсэг).");
                }
                catch (Exception ex) { notes?.Add("«" + BbRebarRoles.DefaultParam + "» параметр нэмж чадсангүй: " + ex.Message.Split((char)10)[0]); }
                finally
                {
                    try { app.SharedParametersFilename = old ?? ""; } catch { }
                    try { System.IO.File.Delete(tmp); } catch { }
                }
                spe = SharedParameterElement.Lookup(doc, BbRebarRoles.ParamGuid);
                if (spe != null && carry.Count > 0)
                {
                    doc.Regenerate();
                    try { InternalDefinition d0 = spe.GetDefinition(); if (!d0.VariesAcrossGroups) d0.SetAllowVaryBetweenGroups(doc, true); } catch { }
                    foreach (var kv in carry)
                    {
                        try { (doc.GetElement(new ElementId(kv.Key)) as Rebar)?.get_Parameter(BbRebarRoles.ParamGuid)?.Set(kv.Value); } catch { }
                    }
                }
            }
            try
            {
                InternalDefinition idef = spe?.GetDefinition();
                if (idef != null && !idef.VariesAcrossGroups) idef.SetAllowVaryBetweenGroups(doc, true);
            }
            catch { }
        }

        static void AllowVaryInGroups(Document doc, Rebar sample, string paramName, List<string> notes)
        {
            try
            {
                Parameter p = paramName == BbRebarRoles.DefaultParam ? (sample.get_Parameter(BbRebarRoles.ParamGuid) ?? sample.LookupParameter(paramName)) : sample.LookupParameter(paramName);
                if (!(p?.Definition is InternalDefinition def) || def.VariesAcrossGroups) return;
                def.SetAllowVaryBetweenGroups(doc, true);
                notes?.Add("«" + paramName + "» параметрийг бүлгийн гишүүнд тус тусдаа утгатай байж болохоор тохируулав.");
            }
            catch (Exception ex) { notes?.Add("«" + paramName + "»-ийг бүлгийн гишүүнд тусад нь бичих тохиргоо амжилтгүй: " + ex.Message.Split((char)10)[0]); }
        }

        /// <summary>Үүргийн утга (шинэ параметр, үгүй бол нэрээр).</summary>
        public static string RoleOf(Rebar r)
        {
            return (r.get_Parameter(BbRebarRoles.ParamGuid) ?? r.LookupParameter(BbRebarRoles.DefaultParam))?.AsString() ?? "";
        }

        /// <summary>Арматурын текст параметрүүдийн нэр (сонгох жагсаалтад).</summary>
        public static List<string> TextParams(Rebar sample)
        {
            var res = new List<string>();
            if (sample == null) return res;
            foreach (Parameter p in sample.Parameters)
                if (p.StorageType == StorageType.String && !p.IsReadOnly && p.Definition != null) res.Add(p.Definition.Name);
            return res.Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
        }
    }
}
