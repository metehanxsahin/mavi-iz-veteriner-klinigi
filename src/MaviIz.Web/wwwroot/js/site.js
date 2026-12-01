// =====================================================================
// Mavi İz Veteriner Kliniği - İstemci Tarafı Davranışları (site.js)
// =====================================================================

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
