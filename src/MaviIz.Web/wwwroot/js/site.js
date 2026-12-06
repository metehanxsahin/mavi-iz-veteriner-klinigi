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

// 2. İstemci tarafı özel doğrulama kuralları (jQuery Validate Unobtrusive):
// _ValidationScriptsPartial yalnızca form sayfalarının altındaki Scripts bölümünde yüklendiği için
// bu kayıtlar DOM hazır olduğunda çalıştırılır; böylece jQuery Validate eklentileri yüklendikten
// hemen sonra ve form alanları taranmadan önce bağdaştırıcılar tanımlanmış olur.
$(function () {
    if (typeof jQuery === "undefined" || !$.validator || !$.validator.unobtrusive) {
        return;
    }

    // Çalışma aralığı bitiş saati doğrulaması (ör. 17:00–13:00 veya 09:00–09:00 reddedilir).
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

    // Evcil hayvan kilo doğrulaması: Türkçe virgül (4,5) veya nokta (4.5) kabul edilir;
    // 0, negatif veya 500 kg üstü değerler sunucuya gitmeden önce tarayıcıda durdurulur.
    $.validator.addMethod("pozitifkilo", function (deger) {
        if (!deger || !deger.trim()) {
            return true;
        }

        const standart = deger.trim().replace(",", ".");
        if (!/^\d+(\.\d{1,2})?$/.test(standart)) {
            return false;
        }

        const sayi = Number(standart);
        return !Number.isNaN(sayi) && sayi > 0 && sayi <= 500;
    });
    $.validator.unobtrusive.adapters.addBool("pozitifkilo");

    // Doğum tarihi doğrulaması: klinik bugünü (yyyy-MM-dd) için gelecekte kalan tarihler engellenir.
    $.validator.addMethod("gelecekteolamaz", function (deger, eleman, enBuyukTarih) {
        if (!deger || !enBuyukTarih) {
            return true;
        }

        return deger <= enBuyukTarih;
    });
    $.validator.unobtrusive.adapters.addSingleVal("gelecekteolamaz", "enbuyuk");
});
