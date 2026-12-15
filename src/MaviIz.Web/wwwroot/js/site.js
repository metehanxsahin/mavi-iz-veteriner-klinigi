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

// 2. İstemci tarafı özel doğrulama kuralları ve Türkçe iletiler (jQuery Validate Unobtrusive):
// _ValidationScriptsPartial yalnızca form sayfalarının altındaki Scripts bölümünde yüklendiği için
// bu kayıtlar DOM hazır olduğunda çalıştırılır; böylece jQuery Validate eklentileri yüklendikten
// hemen sonra ve form alanları taranmadan önce bağdaştırıcılar ile Türkçe iletiler tanımlanmış olur.
$(function () {
    if (typeof jQuery === "undefined" || !$.validator || !$.validator.unobtrusive) {
        return;
    }

    // Yerleşik jQuery Validate kurallarının tarayıcıda asla İngilizce kalmaması için Türkçe karşılıkları:
    $.extend($.validator.messages, {
        required: "Bu alan zorunludur.",
        email: "Lütfen geçerli bir e-posta adresi girin.",
        number: "Lütfen geçerli bir sayı girin.",
        digits: "Lütfen yalnızca rakam girin.",
        date: "Lütfen geçerli bir tarih girin.",
        equalTo: "Girilen değerler birbiriyle eşleşmiyor.",
        min: $.validator.format("Lütfen en az {0} değerini girin."),
        max: $.validator.format("Lütfen en fazla {0} değerini girin."),
        range: $.validator.format("Lütfen {0} ile {1} arasında bir değer girin."),
        minlength: $.validator.format("Lütfen en az {0} karakter girin."),
        maxlength: $.validator.format("Lütfen en fazla {0} karakter girin.")
    });

    // Geçersiz alanlarda Bootstrap 5 is-invalid vurgusunu dinamik olarak açıp kapatır.
    $.validator.setDefaults({
        highlight: function (eleman) {
            $(eleman).addClass("is-invalid");
        },
        unhighlight: function (eleman) {
            $(eleman).removeClass("is-invalid");
        }
    });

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

    // Evcil hayvan kilo doğrulaması:
    // Kullanıcı Türkçe biçimde "4,5" veya noktalı "4.5" girdiğinde virgül noktaya çevrilir ve
    // pozitif sayı olduğu doğrulanır; "-4,5" veya "0" gibi geçersiz girişler gönderimi tarayıcıda
    // durdurur. JavaScript kapalıysa aynı kontrol sunucudaki EvcilHayvanFormViewModel.Validate ve
    // EvcilHayvanServisi.TryKiloMetnindenCevir tarafından kesin olarak yinelenir.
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

    // Hizmet TL ücreti doğrulaması: sıfır veya pozitif, en fazla iki ondalıklı Türkçe/noktalı giriş (ör. 350,50).
    $.validator.addMethod("ucrettl", function (deger) {
        if (!deger || !deger.trim()) {
            return true;
        }

        const standart = deger.trim().replace(",", ".");
        if (!/^\d+(\.\d{1,2})?$/.test(standart)) {
            return false;
        }

        const sayi = Number(standart);
        return !Number.isNaN(sayi) && sayi >= 0 && sayi <= 1000000;
    });
    $.validator.unobtrusive.adapters.addBool("ucrettl");

    // Doğum / uygulama tarihi doğrulaması: klinik bugünü (yyyy-MM-dd) için gelecekte kalan tarihler engellenir.
    $.validator.addMethod("gelecekteolamaz", function (deger, eleman, enBuyukTarih) {
        if (!deger || !enBuyukTarih) {
            return true;
        }

        return deger <= enBuyukTarih;
    });
    $.validator.unobtrusive.adapters.addSingleVal("gelecekteolamaz", "enbuyuk");

    // Sonraki doz tarihi doğrulaması: girilmişse aşı uygulama tarihinden kesinlikle sonraki bir gün olmalıdır.
    $.validator.addMethod("tarihsonra", function (deger, eleman, oncekiAlaniAdi) {
        if (!deger || !oncekiAlaniAdi) {
            return true;
        }

        const form = $(eleman).closest("form");
        const oncekiDeger = form.find("[name='" + oncekiAlaniAdi + "']").val();
        if (!oncekiDeger) {
            return true;
        }

        return deger > oncekiDeger;
    });
    $.validator.unobtrusive.adapters.addSingleVal("tarihsonra", "onceki");
});

// 3. Randevu formunda dinamik uygun saat yenileme (REST API: GET /api/uygun-saatler):
// Üyenin randevu oluşturma veya düzenleme formunda hizmet ya da tarih seçimi değiştiğinde
// gerçek /api/uygun-saatler ucunu çağırarak yetkin hekimleri, kalan 15 dakikalık başlangıç
// saatlerini ve seçili hizmet özetini kullanıcının hayvan seçimini kaybetmeden günceller.
$(function () {
    const form = $("[data-randevu-formu='true']");
    if (form.length === 0) {
        return;
    }

    const uygunlukUrl = form.data("uygunluk-url");
    const haricRandevuId = form.data("haric-randevu-id") || "";
    const hizmetSecimi = form.find("[name='HizmetId']");
    const tarihSecimi = form.find("[name='KlinikYerelTarihi']");
    const hekimSecimi = form.find("[name='VeterinerId']");
    const saatSecimi = form.find("[name='BaslangicSaati']");
    const ozetKutusu = $("#seciliHizmetOzetiKutusu");
    const panel = $("#uygunSaatlerPaneli");

    let onbellekHekimler = null;

    function uygunSaatHatasiniGoster(hataMetni) {
        ozetKutusu.addClass("d-none").empty();
        onbellekHekimler = [];
        hekimSecimi.empty().append($("<option>").val("").text("-- Uygun hekim seçin --"));
        hekimSaatleriniDoldur([], null, null);
        panel.empty().append($("<p>").addClass("small text-danger mb-0").text(hataMetni || "Uygun saatler alınamadı."));
    }

    function hekimSaatleriniDoldur(hekimler, seciliVetId, seciliSaat) {
        saatSecimi.empty().append($("<option>").val("").text("-- Saat seçin --"));
        const hekim = (hekimler || []).find(function (h) {
            return String(h.veterinerId) === String(seciliVetId);
        });

        if (!hekim) {
            return;
        }

        $.each(hekim.uygunSaatler || [], function (_, s) {
            const opt = $("<option>").val(s.baslangic).text(s.etiket);
            if (seciliSaat && seciliSaat === s.baslangic) {
                opt.prop("selected", true);
            }
            saatSecimi.append(opt);
        });
    }

    function paneliYenidenCiz(hekimler, seciliVetId, seciliSaat) {
        panel.empty();

        if (!hekimler || hekimler.length === 0) {
            panel.append($("<p>").addClass("small text-secondary mb-0").text("Seçilen hizmeti verebilen uygun hekim bulunamadı."));
            return;
        }

        const toplamSaat = hekimler.reduce(function (toplam, h) {
            return toplam + ((h.uygunSaatler && h.uygunSaatler.length) || 0);
        }, 0);

        if (toplamSaat === 0) {
            panel.append($("<p>").addClass("small text-secondary mb-0").text("Seçilen tarihte uygun randevu saati kalmadı; lütfen başka bir tarih seçin."));
            return;
        }

        $.each(hekimler, function (_, h) {
            const blok = $("<div>").addClass("mb-2");
            const baslik = $("<div>").addClass("small fw-semibold mb-1").text(h.adSoyad);
            if (h.unvan) {
                baslik.append(" ").append($("<span>").addClass("text-secondary fw-normal").text("(" + h.unvan + ")"));
            }
            blok.append(baslik);

            if (!h.uygunSaatler || h.uygunSaatler.length === 0) {
                blok.append($("<span>").addClass("small text-muted").text("Bu gün için uygun saati yok."));
            } else {
                // Mobil genişlikte iki sütuna sığan dokunmatik saat düğmesi grubu (site.css: .maviiz-slot-grubu).
                const grup = $("<div>").addClass("d-flex flex-wrap gap-1 maviiz-slot-grubu");
                $.each(h.uygunSaatler, function (_, s) {
                    const seciliMi = String(seciliVetId) === String(h.veterinerId) && seciliSaat === s.baslangic;
                    const dugme = $("<button>")
                        .attr("type", "button")
                        .addClass("btn btn-sm " + (seciliMi ? "btn-primary" : "btn-outline-primary"))
                        .attr("data-randevu-slot", "true")
                        .attr("data-vet-id", h.veterinerId)
                        .attr("data-saat", s.baslangic)
                        .text(s.etiket);
                    grup.append(dugme);
                });
                blok.append(grup);
            }

            panel.append(blok);
        });
    }

    function uygunSaatleriGetirVeUygula(hedefVetId, hedefSaat) {
        const hizmetId = hizmetSecimi.val();
        const tarih = tarihSecimi.val();
        if (!uygunlukUrl || !hizmetId || !tarih) {
            return;
        }

        $.getJSON(uygunlukUrl, {
            hizmetId: hizmetId,
            tarih: tarih,
            haricRandevuId: haricRandevuId || undefined
        }).done(function (yanit) {
            if (!yanit || !Array.isArray(yanit.hekimler)) {
                uygunSaatHatasiniGoster((yanit && yanit.hata) || "Uygun saatler alınamadı.");
                return;
            }

            ozetKutusu.removeClass("d-none").html("<strong>Seçili Hizmet:</strong> ").append(document.createTextNode(yanit.hizmetOzeti));
            onbellekHekimler = yanit.hekimler || [];

            const oncekiVet = hedefVetId !== undefined ? hedefVetId : hekimSecimi.val();
            const oncekiSaat = hedefSaat !== undefined ? hedefSaat : saatSecimi.val();

            hekimSecimi.empty().append($("<option>").val("").text("-- Uygun hekim seçin --"));
            let secilecekVet = "";
            $.each(onbellekHekimler, function (_, h) {
                const etiket = h.unvan ? (h.adSoyad + " (" + h.unvan + ")") : h.adSoyad;
                hekimSecimi.append($("<option>").val(h.veterinerId).text(etiket));
                if (String(h.veterinerId) === String(oncekiVet)) {
                    secilecekVet = String(h.veterinerId);
                }
            });

            if (!secilecekVet && onbellekHekimler.length > 0) {
                const ilkUygun = onbellekHekimler.find(function (h) {
                    return h.uygunSaatler && h.uygunSaatler.length > 0;
                }) || onbellekHekimler[0];
                secilecekVet = String(ilkUygun.veterinerId);
            }

            hekimSecimi.val(secilecekVet);
            hekimSaatleriniDoldur(onbellekHekimler, secilecekVet, oncekiSaat);
            paneliYenidenCiz(onbellekHekimler, secilecekVet, saatSecimi.val());
        }).fail(function (xhr) {
            const hataMetni = xhr && xhr.responseJSON && xhr.responseJSON.hata
                ? xhr.responseJSON.hata
                : "Uygun saatler sunucudan alınırken bir hata oluştu.";
            uygunSaatHatasiniGoster(hataMetni);
        });
    }

    // Olay dinleyicileri: Hizmet veya tarih seçimi değiştiğinde daha önce seçili saati temizleyip
    // API'den yeni uygun saat listesini çeker; hekim seçimi değiştiğinde o hekimin saatlerini doldurur.
    hizmetSecimi.on("change", function () {
        uygunSaatleriGetirVeUygula(undefined, "");
    });

    tarihSecimi.on("change", function () {
        uygunSaatleriGetirVeUygula(undefined, "");
    });

    hekimSecimi.on("change", function () {
        const seciliVet = $(this).val();
        if (onbellekHekimler) {
            hekimSaatleriniDoldur(onbellekHekimler, seciliVet, "");
            paneliYenidenCiz(onbellekHekimler, seciliVet, saatSecimi.val());
        } else {
            uygunSaatleriGetirVeUygula(seciliVet, "");
        }
    });

    saatSecimi.on("change", function () {
        if (onbellekHekimler) {
            paneliYenidenCiz(onbellekHekimler, hekimSecimi.val(), $(this).val());
        }
    });

    // Kalan uygun saat düğmelerinden birine tıklandığında gizli/açılır VeterinerId ve BaslangicSaati
    // seçimlerini senkronize eder ve etkin düğme vurgusunu günceller.
    panel.on("click", "[data-randevu-slot='true']", function () {
        const dugme = $(this);
        const vetId = String(dugme.data("vet-id"));
        const saat = String(dugme.data("saat"));

        if (onbellekHekimler) {
            hekimSecimi.val(vetId);
            hekimSaatleriniDoldur(onbellekHekimler, vetId, saat);
            saatSecimi.val(saat);
            paneliYenidenCiz(onbellekHekimler, vetId, saat);
        } else {
            uygunSaatleriGetirVeUygula(vetId, saat);
        }
    });
});

// 4. Admin hizmet ciro raporu (REST API: GET /api/raporlar/hizmetler):
// Filtre değişiminden tablonun güncellenmesine kadar izlenen akış:
// 1) Kullanıcı #raporBaslangic veya #raporBitis tarihini değiştirdiğinde ya da "Raporu Getir"
//    düğmesine bastığında istemcide eksik veya ters tarih sırası ön kontrolü yapılır.
// 2) Geçerli aralıkta /api/raporlar/hizmetler?baslangic=...&bitis=... ucuna GET isteği atılır;
//    Admin yetkisi veya ters tarih gibi sunucu redlerinde HTTP 400/401/403 hata kutusu gösterilir.
// 3) Sunucudan boş dizi ([]) dönerse tablo temizlenir ve bilgi kutusunda kayıt bulunmadığı yazılır.
// 4) Satırlar geldiğinde her değer DOM'a .text(...) ile güvenle eklenerek tablo gövdesi ve
//    toplam adet/ciro alt satırı sayfa yenilenmeden güncellenir.
$(function () {
    const raporFormu = $("#hizmetRaporFiltreFormu");
    if (raporFormu.length === 0) {
        return;
    }

    const raporApiUrl = raporFormu.data("rapor-api-url");
    const baslangicAlani = $("#raporBaslangic");
    const bitisAlani = $("#raporBitis");
    const hataKutusu = $("#raporHataKutusu");
    const bilgiKutusu = $("#raporBilgiKutusu");
    const yukleniyorEtiketi = $("#raporYukleniyor");
    const tabloGovdesi = $("#raporTabloGovdesi");
    const tabloToplam = $("#raporTabloToplam");
    const sayiBicimi = new Intl.NumberFormat("tr-TR");
    const tlBicimi = new Intl.NumberFormat("tr-TR", {
        minimumFractionDigits: 2,
        maximumFractionDigits: 2
    });

    function durumlariTemizle() {
        hataKutusu.addClass("d-none").text("");
        bilgiKutusu.addClass("d-none").text("");
    }

    function bosTabloGoster(mesaj) {
        tabloToplam.addClass("d-none").empty();
        tabloGovdesi.empty().append(
            $("<tr>").append(
                $("<td>")
                    .attr("colspan", 4)
                    .addClass("text-center text-secondary py-4")
                    .text(mesaj)
            )
        );
    }

    function hataGoster(mesaj) {
        hataKutusu.removeClass("d-none").text(mesaj);
        bosTabloGoster("Geçerli bir tarih aralığı seçildiğinde rapor satırları burada listelenir.");
    }

    function tabloyuDoldur(satirlar) {
        tabloGovdesi.empty();
        tabloToplam.empty();

        if (!Array.isArray(satirlar) || satirlar.length === 0) {
            bilgiKutusu
                .removeClass("d-none")
                .text("Seçilen tarih aralığında tamamlanmış randevu bulunamadı (API yanıtı: []).");
            bosTabloGoster("Seçilen aralıkta tamamlanmış hizmet kaydı yok.");
            return;
        }

        let toplamAdet = 0;
        let toplamKurus = 0;

        $.each(satirlar, function (_, s) {
            toplamAdet += Number(s.tamamlananAdet || 0);
            toplamKurus += Number(s.ciroKurus || 0);

            const tr = $("<tr>")
                .append($("<td>").addClass("fw-semibold").text(s.hizmetAdi))
                .append($("<td>").addClass("text-end").text(sayiBicimi.format(s.tamamlananAdet)))
                .append($("<td>").addClass("text-end font-monospace").text(sayiBicimi.format(s.ciroKurus)))
                .append($("<td>").addClass("text-end fw-semibold").text(s.ciroTlMetni));
            tabloGovdesi.append(tr);
        });

        const toplamTlMetni = tlBicimi.format(toplamKurus / 100) + " TL";
        const toplamSatiri = $("<tr>")
            .append($("<td>").text("Genel Toplam"))
            .append($("<td>").addClass("text-end").text(sayiBicimi.format(toplamAdet)))
            .append($("<td>").addClass("text-end font-monospace").text(sayiBicimi.format(toplamKurus)))
            .append($("<td>").addClass("text-end").text(toplamTlMetni));

        tabloToplam.append(toplamSatiri).removeClass("d-none");
    }

    function raporuYukle() {
        const baslangic = (baslangicAlani.val() || "").trim();
        const bitis = (bitisAlani.val() || "").trim();

        durumlariTemizle();

        if (!baslangic || !bitis) {
            hataGoster("Lütfen hem başlangıç hem de bitiş tarihini seçin.");
            return;
        }

        if (baslangic > bitis) {
            hataGoster("Başlangıç tarihi bitiş tarihinden sonra olamaz.");
            return;
        }

        yukleniyorEtiketi.removeClass("d-none");

        $.getJSON(raporApiUrl, {
            baslangic: baslangic,
            bitis: bitis
        }).done(function (yanit) {
            tabloyuDoldur(yanit);
        }).fail(function (xhr) {
            const hataMetni = xhr && xhr.responseJSON && xhr.responseJSON.hata
                ? xhr.responseJSON.hata
                : "Rapor verileri alınırken sunucudan hata yanıtı döndü (HTTP " + (xhr.status || 500) + ").";
            hataGoster(hataMetni);
        }).always(function () {
            yukleniyorEtiketi.addClass("d-none");
        });
    }

    raporFormu.on("submit", function (e) {
        e.preventDefault();
        raporuYukle();
    });

    baslangicAlani.add(bitisAlani).on("change", function () {
        raporuYukle();
    });

    // Ekran ilk açıldığında varsayılan tarih aralığının raporunu API'den otomatik getir.
    raporuYukle();
});

// 5. Yerel kısa ömürlü Identity bearer belirteci alma formu:
// Kullanıcı oturum çerezi ve __RequestVerificationToken korumalı POST isteği ile sunucudan
// yalnızca kendi kimliğine bağlı kısa ömürlü belirteci alır; token konsola veya URL'ye yazılmaz.
$(function () {
    const belirtecFormu = $("#erisimBelirteciFormu");
    if (belirtecFormu.length === 0) {
        return;
    }

    const sonucAlani = $("#belirtecSonucAlani");
    const belirtecDegeri = $("#belirtecDegeri");
    const belirtecSuresi = $("#belirtecSuresi");
    const hataKutusu = $("#belirtecHataKutusu");
    const kopyalaDugmesi = $("#belirtecKopyalaDugmesi");

    belirtecFormu.on("submit", function (e) {
        e.preventDefault();
        hataKutusu.addClass("d-none").text("");

        $.ajax({
            url: belirtecFormu.attr("action"),
            type: "POST",
            data: belirtecFormu.serialize()
        }).done(function (yanit) {
            if (!yanit || !yanit.accessToken) {
                hataKutusu.removeClass("d-none").text("Sunucudan geçerli erişim belirteci alınamadı.");
                return;
            }

            const dakika = Math.round(Number(yanit.expiresIn || 1800) / 60);
            belirtecSuresi.text("Geçerlilik: " + dakika + " dakika");
            belirtecDegeri.val(yanit.accessToken);
            sonucAlani.removeClass("d-none");
        }).fail(function (xhr) {
            hataKutusu
                .removeClass("d-none")
                .text("Belirteç üretilemedi (HTTP " + (xhr.status || 500) + ").");
        });
    });

    kopyalaDugmesi.on("click", function () {
        const metin = belirtecDegeri.val();
        if (metin && navigator.clipboard && navigator.clipboard.writeText) {
            navigator.clipboard.writeText(metin).then(function () {
                kopyalaDugmesi.text("Kopyalandı");
                setTimeout(function () {
                    kopyalaDugmesi.text("Kopyala");
                }, 1500);
            });
        }
    });
});
