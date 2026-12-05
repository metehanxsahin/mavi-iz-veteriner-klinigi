// =====================================================================
// Mavi İz Veteriner Kliniği - İstemci Tarafı Davranışları (site.js)
// =====================================================================

// 1. Etkin menü işaretlemesi:
// Sayfa DOM ağacı tamamen yüklendiğinde jQuery üzerinden çalışır; tarayıcıdaki
// geçerli yol (pathname) ile eşleşen üst menü bağlantısını etkin olarak işaretler.
$(function () {
    const geciciYol = window.location.pathname.toLowerCase();

    $(".maviiz-navbar .nav-link").each(function () {
        const baglanti = $(this);
        const hedef = (baglanti.attr("href") || "").toLowerCase();

        if (hedef === geciciYol || (geciciYol === "/" && hedef === "/home/index")) {
            baglanti.addClass("active").attr("aria-current", "page");
        }
    });
});

// 2. Çalışma aralığı bitiş saati doğrulaması:
// Klinik çalışma saatleri formunda Bitiş Saati alanının Başlangıç Saati alanından
// kesinlikle büyük olduğunu sunucuya gitmeden önce tarayıcıda kontrol eder.
// (Örneğin 17:00–13:00 veya 09:00–09:00 girişi form gönderilmeden engellenir;
// JavaScript kapalı olsa bile sunucudaki IValidatableObject ve servis aynı kuralı uygular.)
if (typeof jQuery !== "undefined" && $.validator && $.validator.unobtrusive) {
    $.validator.addMethod("saatsonra", function (deger, eleman, baslangicAlaniAdi) {
        if (!deger || !baslangicAlaniAdi) {
            return true;
        }

        const form = $(eleman).closest("form");
        const baslangic = form.find("[name='" + baslangicAlaniAdi + "']").val();
        if (!baslangic) {
            return true;
        }

        return deger > baslangic;
    });

    $.validator.unobtrusive.adapters.addSingleVal("saatsonra", "baslangic");
}
