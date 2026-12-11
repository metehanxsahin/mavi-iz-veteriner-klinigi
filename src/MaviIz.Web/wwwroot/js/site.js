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

// 3. Randevu formunda dinamik uygun saat yenileme:
// P13 REST API hazırlanana kadar MVC üzerinden RandevularimController.UygunSaatler ucunu çağırarak
// hizmet veya tarih değiştiğinde yetkin hekimleri, kalan 15 dakikalık saatleri ve seçili hizmet özetini
// kullanıcının hayvan seçimini kaybetmeden günceller.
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
                const grup = $("<div>").addClass("d-flex flex-wrap gap-1");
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
            if (!yanit || !yanit.basarili) {
                ozetKutusu.addClass("d-none").empty();
                onbellekHekimler = [];
                hekimSecimi.empty().append($("<option>").val("").text("-- Uygun hekim seçin --"));
                hekimSaatleriniDoldur([], null, null);
                panel.empty().append($("<p>").addClass("small text-danger mb-0").text((yanit && yanit.hata) || "Uygun saatler alınamadı."));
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
        });
    }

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
