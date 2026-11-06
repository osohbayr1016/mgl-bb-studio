using System.Collections.Generic;
using System.Linq;

namespace MglBb.Core
{
    /// <summary>Transaction-ий алдааг хэрхэн шийдэх горим (<c>BbSwallowWarnings</c>).</summary>
    internal enum BbFailureMode
    {
        /// <summary>Хамгаалалтгүй: Revit-ийн шийдлийг шууд хэрэглэнэ (зөвхөн gate-ийн харьцуулалтад).</summary>
        Legacy,
        /// <summary>Арматур үүсгэх: хэмжээс / шошго / MRA хөндөгдвөл буцаана; шинэ арматурын алдааг Revit-ийн шийдлээр.</summary>
        KeepAnnotations,
        /// <summary>Бусад бүх хэрэгсэл: энэ ажиллагааны тэмдэглэгээг л шийднэ, бусдын зүйлийг устгах шийдэл бол буцаана.</summary>
        Protect,
    }

    /// <summary>Алдаанд оролцсон элемент.</summary>
    internal struct BbFailureElement
    {
        /// <summary>Хэмжээс, шошго эсвэл MRA.</summary>
        public bool Annotation;
        /// <summary>Энэ ажиллагаа энэ харагдацад шинээр тавьсан.</summary>
        public bool OwnNew;

        public BbFailureElement(bool annotation, bool ownNew) { Annotation = annotation; OwnNew = ownNew; }
    }

    /// <summary>
    /// Revit-ийн шийдэл (<c>ResolveFailure</c>) ихэвчлэн хамааралтай элементийг устгадаг бөгөөд workshared загварт тэр устгалт Synchronize-оор бусдад очдог.
    /// Тиймээс шийдэж болох эсэхийг энд шийднэ — Revit-гүй, тестлэгдэнэ.
    /// </summary>
    internal static class BbFailurePolicy
    {
        /// <summary>true = шийдэхгүй, transaction-ийг буцаана.</summary>
        /// <param name="mode">Хэрэгслийн горим.</param>
        /// <param name="failing">Алдаатай элементүүд.</param>
        /// <param name="additional">Алдаанд дурдагдсан бусад элементүүд.</param>
        /// <param name="deletes">Revit-ийн сонгосон шийдэл элемент устгадаг.</param>
        public static bool MustRollBack(BbFailureMode mode, ICollection<BbFailureElement> failing, ICollection<BbFailureElement> additional, bool deletes)
        {
            if (mode == BbFailureMode.Legacy) return false;
            IEnumerable<BbFailureElement> all = failing.Concat(additional);
            if (mode == BbFailureMode.KeepAnnotations) return all.Any(e => e.Annotation);
            if (all.Any(e => e.Annotation && !e.OwnNew)) return true;
            // Устгах шийдэл: зөвхөн энэ ажиллагааны тэмдэглэгээг.  Үл мэдэгдэх (элементгүй) эсвэл бусад элемент (арматур г.м. — түүнтэй хамт шошго нь устана) бол буцаана.
            return deletes && (failing.Count == 0 || failing.Any(e => !(e.Annotation && e.OwnNew)));
        }
    }
}
