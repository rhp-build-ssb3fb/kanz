using System.Collections.Generic;

namespace Kanz.UI;

public static class Strings
{
    private static readonly Dictionary<string, (string ar, string en)> Map = new()
    {
        ["app"] = ("كنز", "Kanz"),
        ["tagline"] = ("مكتبة روابطك، على جهازك", "Your library, on your machine"),
        ["search"] = ("ابحث في كل شيء… العنوان، الوسم، ونص الصفحة", "Search everything… title, tag, page text"),
        ["all"] = ("كل الروابط", "All bookmarks"),
        ["unsorted"] = ("غير مصنّف", "Unsorted"),
        ["favorites"] = ("المفضلة", "Favorites"),
        ["duplicates"] = ("المكررة", "Duplicates"),
        ["broken"] = ("روابط مكسورة", "Broken links"),
        ["trash"] = ("السلة", "Trash"),
        ["collections"] = ("المكتبات", "Collections"),
        ["tags"] = ("الوسوم", "Tags"),
        ["saved"] = ("عمليات بحث محفوظة", "Saved searches"),
        ["add"] = ("حفظ رابط", "Save link"),
        ["import"] = ("استيراد", "Import"),
        ["export"] = ("تصدير", "Export"),
        ["settings"] = ("إعدادات", "Settings"),
        ["grid"] = ("شبكة", "Grid"),
        ["list"] = ("قائمة", "List"),
        ["sort_added"] = ("الأحدث", "Newest"),
        ["sort_title"] = ("الاسم", "Title"),
        ["open"] = ("فتح في المتصفح", "Open in browser"),
        ["copy"] = ("نسخ الرابط", "Copy link"),
        ["edit"] = ("تعديل", "Edit"),
        ["delete"] = ("حذف", "Delete"),
        ["restore"] = ("استرجاع", "Restore"),
        ["note"] = ("ملاحظة", "Note"),
        ["highlights"] = ("الهايلايتس", "Highlights"),
        ["no_highlights"] = ("لا هايلايتس بعد. حدد نصاً من الصفحة أو اكتبه هنا.", "No highlights yet. Select text on the page or type it here."),
        ["add_highlight"] = ("أضف هايلايت", "Add highlight"),
        ["save_note"] = ("حفظ الملاحظة", "Save note"),
        ["note_ph"] = ("اكتب ملاحظتك عن هذا الرابط…", "Write your note about this bookmark…"),
        ["saved_text"] = ("نص الصفحة المحفوظ", "Saved page text"),
        ["saved_ok"] = ("تم الحفظ", "Saved"),
        ["reader_hint"] = ("القراءة من النسخة المحفوظة، بدون إنترنت.", "Reads the saved copy, no internet needed."),
        ["reader"] = ("القراءة", "Read"),
        ["offline_copy"] = ("نسخة محفوظة", "Saved copy"),
        ["no_copy"] = ("لا توجد نسخة محفوظة", "No saved copy"),
        ["empty_title"] = ("لا شيء هنا بعد", "Nothing here yet"),
        ["empty_body"] = ("اسحب صفحة أو رابطاً إلى النافذة، أو اضغط حفظ رابط.", "Drag a page or a link into the window, or press Save link."),
        ["items"] = ("رابط", "bookmarks"),
        ["results"] = ("نتيجة", "results"),
        ["ms"] = ("مللي ثانية", "ms"),
        ["image"] = ("الصورة", "Image"),
        ["image_from_site"] = ("جلب من الموقع", "Fetch from site"),
        ["image_paste"] = ("لصق من الحافظة", "Paste from clipboard"),
        ["image_upload"] = ("رفع من الجهاز", "Upload from device"),
        ["image_page"] = ("صور من الصفحة", "Images from the page"),
        ["merge"] = ("دمج", "Merge"),
        ["merge_keep"] = ("احتفظ بهذا", "Keep this one"),
        ["dupes_url"] = ("نفس الرابط", "Same link"),
        ["dupes_title"] = ("نفس العنوان", "Same title"),
        ["thumb_progress"] = ("تجديد المصغرات", "Refreshing thumbnails"),
        ["pause"] = ("إيقاف مؤقت", "Pause"),
        ["resume"] = ("متابعة", "Resume"),
        ["index"] = ("الفهرس", "Index"),
        ["lang"] = ("English", "العربية"),
        ["dark"] = ("الوضع الليلي", "Dark mode"),
        ["import_hint"] = ("HTML من كروم وإيدج وفايرفوكس، Bookmarks JSON، Raindrop، CSV، وقائمة روابط.", "Chrome/Edge/Firefox HTML, Bookmarks JSON, Raindrop, CSV, URL list."),
        ["export_hint"] = ("HTML يفتح في أي متصفح، أو JSON لكروم، أو CSV، أو نسخة كاملة بالملفات.", "Browser HTML, Chrome JSON, CSV, or a full backup with files."),
        ["browser_import"] = ("من المتصفح مباشرة", "Straight from a browser"),
        ["browser_import_hint"] = ("اختر ملف Bookmarks من ملف تعريف كروم أو إيدج، أو ملف bookmarks.html من فايرفوكس.", "Pick Chrome/Edge Bookmarks or Firefox bookmarks.html."),
    };

    public static string Get(string? lang, string key)
    {
        if (!Map.TryGetValue(key, out var pair)) return key;
        return lang == "en" ? pair.en : pair.ar;
    }
}
