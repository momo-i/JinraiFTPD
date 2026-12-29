// ============================================================================
// ファイル名 : ShiftJisDecoder.cs
// 機能概要   : 外部パッケージ非依存の厳格 Shift_JIS (CP932 / JIS X 0208) デコーダー
// 作成者     : momo-i
// 作成日     : 2026-12-29
// 更新日     : 2026-12-29
// ============================================================================

using System.IO.Compression;
using System.Text;

namespace JinraiFTPD.Core.Security;

/// <summary>
/// [ShiftJisDecoder] System.Text.Encoding.CodePages に依存せず Shift_JIS (CP932) を厳格に UTF-16 文字列へ復号します。
/// </summary>
internal static class ShiftJisDecoder
{
    private const int LeadCount = 60;
    private const int TrailCount = 188;

    private static readonly Lazy<char[]> DoubleByteTable = new(LoadTable);

    // GZip 圧縮済み CP932 2 バイト文字 (60 leads x 188 trails) -> UTF-16LE マッピングテーブル
    private static readonly string CompressedTableBase64 = string.Concat(
        "H4sIAAAAAAAC/+y7VXBbTfvtmcQOM3NiO3EYduIwM0csS7KYGSy0yGILLAttSbYMYWZ6w8zMDHtvBd8wJw5o/nNzqs6ZM+dq",
        "Zs5cfL/L7l6r66l+umpVV3UDoCHQCGiVbpP+BfRI90z3TTdMJ4FqYFeDGel1DaalU+np6T/AX6AGqAUygEeIxkAToCnwG+ic",
        "1S6rbXpKmpbOzaGkB2TlZnXL6p7VK6t3VrN083QnoDMwOT01TU5T082A5kALoCXQCmgNtAHaAu2A9kDLdOv09gZ3Gnxv0DvN",
        "yOmV7pPm5fBz+uSMyZk1YMaAbQ1GZ+VlZWQ/S2emwTSUbpzOSDdJt0hnpdc2aDKg8YALuVdyL+eeyT2duzx3We7O3B25h3IP",
        "5k7O6gBEskPZ4exodkegwf+UZjktc0py3Dn2HEfOkJzBOf/j/MCcQTlw+nr2zewGORk5/3OPrJzVOR36NcppmsPMweSIcsQ5",
        "PXKm5vTOGZszNGfY/6AZmg1kyQdIB4gGZGVlZ+35b+Pvcxv8L2mXbp/ukO6Y7pTunO6S7prulu6e/u9XZKdz0v3S/dO56QHp",
        "gelB6cHpIemh6WHp4ekR6ZFpID0qPTqdlx6THpselx6fnpCemJ703znMTM9Kz07PSc9Nz0vPTy9IL0wvSi9OL0kvTSPSyDQq",
        "jU5j0tg0Lo1P56cJaWKalC74b/qZwCxgNjAHmAvMA+YDC4CFwCJgMbAEWAogACSAAtAABsACOAAP5AMEgAiQgAKADFAAKkAD",
        "6AADYAIsgA1wAC7AA/iAABACIkAMSAApIAPkgAIoBJSAClADGkAL6IAiQA8YACNgAsxAMWABrIANsAMOwAm4gBLADXgAL+AD",
        "SgE/UAYEgCAQAsJABIj+33TAcmAFsBJYBawG1gBrgXXAemADsBHYBGwGtgBbgW3AdmAHsBPYBewG9gD/AHuBfcB+4ABwEDgE",
        "HAaOAEeBY8Bx4ARwEjgFnAbOAGeBc8B54AJwEbgEXAauAFeBa8B14AZwE7gF3AbuAHeBe8B94AHwEHgEPAaeACAAATCQAp4C",
        "z4DnwAvgJfAK+Bd4DbwB3gLvgPfAB+Aj8An4DHwBvgLf/i8VhDMiGdGM8oyKjFhGPCORUZlRlZHMqM6oyajNqMtYlrE8Y2XG",
        "qozVGWsy1masy1if8T/qt2fsyNiZsStjd8aejH8y9mbsy9ifcSDjYMahjMMZRzKOZhzLOJFxMuNUxumMMxlnM85lNPh/kHaZ",
        "7TM7ZHbM7JTZObNhZpfMrpndMrtn9sjsmdkrs3dmn8y+mVmZ2Zk5mf0y+2fmZg7IHJg5KHNw5pDMoZnDModnjsgcmfm/9gcy",
        "R2WOzszLHJM5NhOdOS5zfOaEzImZkzInZ07JnJo5LXN65ozMmZmzMmdnzsmcmzkvc37mgsyFmYsyF2cuyVyaichE/q/8cxvl",
        "tsptl9stt1Nur9xhuf1zx+ROyW2Ym5HbNrdjbs/crrn9cvNyh+ZOzl2cm5U7MndQ7vjc6bm9c4Hc3NwJubNyG/yH//Af/j+B",
        "0Z/Zn9Wf3Z/Tn9uf15/fX9Bf2F/UX9xf0l/aX9Zf3l/Rv7C/sr+qPyObmc3KZmdzsrnZvGx+tiBbmN2gwcK8Tnk5eUvzuuUN",
        "zMvIG5eHziPktc4bkNcvb2jeorzJedV5NXm1eYG8YN7JvOV5/+PexrzeQF+gS/alvOzsVaNXj14zeu3odaNHjR49euLo4jxz",
        "nikP81+ZYWjOiJz2/5UZVudk5fTNOfJfuWHwf2WR/5zc/z6qEV3wGQXTY0dxPZmD2N9IOSGNs5cDZdjAgNi5srdcnnON/Wsy",
        "KhhIWM4tZCXJV0nGki8JlvmwOZDswqoz/ePxknfTmrPjvAWCMxVlcST/GaIFcimyBrkQ9Sl/POkmqWFBc8oTRlumgtmR11i4",
        "X4HUKDS/9JvN780nrG2cbE+jUnzIEJqMrUCsRjwh7LAeC70vaoD4SFwhmxAabRjkKLWPrJ6JVmAP4SAcmP+L1Jn+KfFa+tQ6",
        "3MWKKWLLYr/iLXGfsW7yFcUhy/Hgy5gcS6nZb2iPiBb9tg2QdcvPxPcW93BNrn5GWo/lSR+qgxWz8sOIxaFPMaSjVSWE3YMH",
        "yIX0LN5nXqZgguSzZLCUrD6rRRjGJD7ayR6G721kh3Sj5rz2VOUaRsNSX9mOioBwM7YE3eG/4t0c0i7yN9ogxnr2F/YRSSd5",
        "QNGpkFR4q3C6qmGx1n7NHncxQuRIzxoh8SC3QJKr+YkeQeKSrPSH9IOseu4Q0UDxLnGp6pgl3zuspk3NydrllJjE6MhEL6bs",
        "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",
        "FP8jPig+Lb4gviF+In4jfi3+LH4vPlzbTNJR0knSU9Jf0k9Ck+AlLIlIYpeUSaokNklSUiwRSFSSiCQkOSn5KLkhOSS5Izkl",
        "eSTZItkuOSzZL3kgeS+5J/lX0le61DNOOlQ6VTpB2l06Vpon7SBtJWVLo1KOtECql5KkAWmF9KncJf0p7SxrIdstPSN9Lt0r",
        "PS19I30svSh9Kb0uPSWtl96TPpXekv4rfScdLpPJRsi6y5QyumyarJ9MLBsq08qWyvrKZssmyRCy/rK0rLdsgswu2yBLyM7J",
        "/pHdkB2SbZWdlO2Q3ZTdkgVlq2XHZXWymfL28iWKN7Ifsr+y6fJPslHy97LR8ouyafKO8u+yErlBXiS3ya1yuZws/yyXyu1y",
        "k5woD8jD8uNynnynfKV8uXyVfJ/8tHyD/In8lvyN/Kb8rvyj/J38gby5oqWiXt5e0VDRVvFX3lPRQ6GW91Z0U/RVAIppitEK",
        "tIKtqFREFFsVHxWbFHsVOxVbFE8UFxSPFPcUzQv/KHoVdi/kFuILPYW8QlbhksL8QklhsPBXobOwonBd4abCO4X7Cg8XXi88",
        "V3iz8HIhWPim8EXh18LfhT8L04Wtle2UPZWDlMOVw5SAcrRysnKKcrpyhnKecrGSqFQri5V2pU3pVkaUMeUK5VrlPuUO5Qnl",
        "aeVJ5WXldSWsBJWQ8qfyu7ItqquqhaqXqouqt2qMaqRqsCpXNU2FUCFVd2sJKpFKoFKoilQalVFlUJ1V7VRdVh1QHVU9U71T",
        "PVatUDdWy9W56h+q0epJarx6upquJqlnqilqoVqhZqtFaq26WF2qrlWvVZ9XX1HfVH9UgeqU+oX6lfqd+pP6g/qj+of6uzpT",
        "k6FprGmlaaNprems6ajpoxmgGaaZopmjWapZpFmoIWvmaQo0Qg1Hw9eINVJNkUarKdG4NWqNT+PV2DXlmipNjWa1ZqXmuGan",
        "5oRmt+aQZq/moGa75pLmvOa65p4mpXms+atJa35rGmo/aOo1nzSfNS21rbXNtX21A7VZ2mxtjra/dowW0E7Wztcu0M7TUrRE",
        "LVPL0gq0Qq1Iy9dKtAqtUqvVFmlNWqvWofVoS7UBbUwb1VZqq7TbtLu0e7X7tPu1x7WXtLe117WPtZD2mfaF9l/tyJJf2ma6",
        "prpM3WBdf10fXa5ugK6nbrxugm6+rkAn0Il1ZB1XZ9EV6/S6gK5UF9Yt09Xqtun26PbpjugO6g7pDujO6C7p7uju6x7qUrp3",
        "ut+6VkUdigbos4qG6OcWBYrURSVFpqKqIn/RyqLdRRuKthZdKzpddKHoZtHhooNFp4rOF70pelF0v+hP0ZeipvoO+vb67vph",
        "+qH6GXqGnqCn6wv0eD1Wb9Bb9D59jX6tfnHdBv0W/U79Pv1+/Tn9Lf0L/Rs9pE/pmxlaG7oZuhuyDH0NVv0ow2TDNMN4w2wD",
        "wbDQwDSwDEJDTZ3CoDeYDR5D3FBhSBhihvWGs4Zthj2GU4aThiMGR+iM4bzhkuGK4ZbhhuGe4b7hkQEywIbnhreGD4ZGxrbG",
        "FsYmxjxjN2N3Yx/jWOMg4zgjymgwZhqXGlsalxjnGjVGrlFt5BsVxkKjxCgz1hgTxjpjmbHaWGUsNUaMQSPVWGm8YDxmvGi8",
        "YtxlPG18ZHxlbG/qZHpufGZkmBqYmpo6mj4bvxu7mlqbvhn7mQaahpj6msabhpqmmpaYZptwJqRphgllIproJo4p38Q1SUwa",
        "k8MUMq0ybTatMG00LTetM+007TBtN20x7TMdMh01nTIdN901XTc9NMGmycn3pk+mL6ZvpnpTE3Mjcy9zZ3ML81zzYvMI82jz",
        "dPNY8zyzypxvRpiVZoFZZkaa2eao2Wsmm4Nmszlp3m/eYl5p3m0+Yz5k3mieWrzCvNX80LzXXGfeZr5rfmR+an5s/mX+ZIbM",
        "jYtbFPcrzi7uUDyquG9x8+KWxTnF84p5xZOLxxZPLJ5dPL54dPGkYn4xtTi/mFZMKi4o1heLioXFpmJjsaP4ltlcvCVoKfYU",
        "e4v9xZHiUHG0uLw4VhwoThZXF0+wTLLMtSyxLLUgLCgL2oK34CxEC93CsAgsQgvfUmSxW0osDovH4rb4LeWWWkuNpcqy0rLV",
        "ssOyz7LFssey11JYespy2nLecsty0wJZnlteWT5bfloeJppYM60trR2s3azdrb2s2dZB1unWydZF1nlWjJVoLbDSrSyrwKqy",
        "Kq0Kq9aqt5qtFqvTWmJ1WZPWqLXKutkaQm+yPrA+s96zPrKetN633rY2t723frT2tA229bONtC22lcbm2abZsDa07be10Caz",
        "cW08m9rmsHlsPpvVZrcts1XYVtlW2ui2qG29bZttt+2wba/tkO2o7bhtv+2c7ZLtmu2e7a7trO2+7YkNtL2w1dt+2f7aGtob",
        "2Rvbm9pb2Fvb29m72Afbh9on2PPsM+wkO9FOtRfY6XaOnWUX2EV2sX2EvdCusxfZi+1l9oh9o73OfsC+yQ7ZU/Yn9uv2L/bP",
        "9np71JHh+GX/aX9sb+J4aG/uuGcf6xjj6OIY7RjlmOGY6EA55jpGOoY6ujq6OVyOKscGR51jhSPm6OcIONwOn8Pk2O1QOTSO",
        "ZQ6vY53ji6Oj87XjsuOPI8N519HSeczx3dHUCTo+OVo7c5xZzkOOCc4mrl8OqXOIc4qzwOV06pxi52anzGl3Cp3znMOccqfe",
        "OdZ53sly7nMecdY57zkvOQ847zuvOo85TztvO5c7s11p5xdnV1c31zBXX1dnVyfXb+cMF9tFdC1wzXQ1KlnswrusrlUujyvs",
        "8rnWuaSuclfS9a/L7ap26VzFrpDrnGu/64prn+uq65brkeuZ66Hrp6tFSceSliV/XfWuJiU5JT1KgJLpJUtL8AhcCb2EX1JY",
        "Ei1ZWbK+ZENJaYm/ZE/J1pKTJadLtpWcK+nn2Vhys+RxyauSNyVPSh6UvC/p4G7ibuZu4M5w/ypp727ubu3+WdLCPcY93T3e",
        "Pdmd6x7s7uFmuOnuIvcSN8KtdhPcArfMTXJj3Wy3yN3Ys8Jd57a7t7ovuA+5j7qvum/HNrpPune6z7hPuw+437s/uUF3W09r",
        "z1/3N/d3dxvPdXd7TxdPZ0+OJ9szyjPOM9Ez0DPZM8czy4PxkDw0D8sj9tg8xZ5aj8Zj9uz2KD12T9wT8WzxVHpWeMo8qzzb",
        "PEc82z0nPCc9Nz13Pfc8jzw/PY28vz1fPC89nzyZ3lbeFt6O3tnePt5c7xDvUO9M7xzvZO847wTvEm9vL8NL8/K8HK/UK/LK",
        "vWqvzlvsdXg9Xp836k14l3vXe9d4N3m3end493sPeY94j3rvex96H3lfeL94f3gzfF187XytfD19vX25vnG+mT6yD+Ob51vg",
        "M/mkPomP5XP57D6nb51vuS/sW+1b46vyrfSd9F3yHffd9732ffa98D31ffR1KgV9sO+777Hvga9VadPSHqWQr0tpu9KupVml",
        "eaUb4wNKh5ZOKx1UOrN0SSmyFFG6sDS/lFxaUCoupZdKSuWl6lJzqbXUXxoojZRGS2OllaVVpZP8M/3T/Qv8S/wIP8qP97P8",
        "En+R3+C3+71+l9/nL/MH/OV+kz/h783a7N/gP+Tf4d/p3+Lf4z/rP+Z/6k/57/v/+Ov9v/yZZY3LWpQ1LWtb1rqsXRmirmPZ",
        "JX+nsi5l/DJpWWGZqsxWVll2vOxw2f6yK2X3y26XXSx7UHah7N+y12VPylJlv8uaBZoH0mW9A30C7QJ9A7MCYwNAYExgUWB+",
        "YGFgSQAVWBAgBTgBRmBIgB3AB7QBZcAUsAXcAVfAGSgN+ALRQDhQHqgMbAgsD2wKbAucDmwPHA6cCpwNXAg8CKQCvwO/Aq8D",
        "fwMtgo2DnYMdgt2DHYO9gn2DPYOtggOCecHJwYnBucFZwWnBJcGFwXlBRJAQpARZQXaQE6wO1gVXBjcHtwb/Cd4PPgvCwX+D",
        "74Pu0Jdg49DPYH2wfahzKDvUOtQn1CXUMjQwNC40NjQx9COIDKFC6BAm1Ca0MDQtlB8ihmghQUge0obWxZQhe8gcsoWsIV/I",
        "GwqG1oW2hraHdofg0NPQAtaDUKNwh3D38OgwEF4Uzg8Tw+wwNywMq8LKcGnYG7aHV4Q3hreGN4R3h3eF94ePho+Fz4UvhK+G",
        "b4efhKHwg/Dv8Nfwt3CfSDrcKTIs0jnSPkKLECJzIwsjnMiCSEVkemRxBBWpjsQi0UgyUhC5EtkX+SfyKtI2Wh+ZEx0R7R7N",
        "ifaI9otOio6NTo5SooyoKSqL5ke3RTdFN0fLo/uit6N3oi+jz6J3oyeij6JXo2ejT6M9yjuVdyzPKG9a3q58XPnQ8rHl2eWT",
        "ymeWY8rnlJPLGeWsclq5qHxwRFGuKdeVm8sLyk3lxeW2cku5vcJd4asor4hVJCoqK5ZVrKtYW7G54mDFgYp9FYcrzld8k5+o",
        "uFRxseJWxc2K2xUPK6CKZxVwRXZsUGxEbGRsVmxJDBlbHNPFKDFajBqjx3gxZUwSK4slYhWxeGxDbG1se2xHbFtsV2xPbG9s",
        "X+xy7ELsXOxSbKn3Yax1/FbsZywz3iTeLN4x3ibePt423iXePd4/PiQOxCfGp8anxefE58UXxGfFF8YpcUacE+fFBfHrGHG8",
        "MK6Pu+KmuC1uiJfES+PBeCheHV8XXxNfGd8Z3xU/ET8dPxu/EH8YfxtH1n2KPzF8i3+Nt020SkxI9E9kJ8YnpibmJZCJxQlx",
        "Qp5QJAoT6oQqsSGxNbE9sSdxMnEicTrxKvE6kVHZvLJDZafKbpXZlb0r+1T2r8yqHFY5onJq5bTKWZULK+dWoioXV6IrMZVL",
        "KvGV8cpE5erKzZVbKg9WPql8UPmo8m7ltcq3le8qP1Z+qvxV+aOyYVXbqsZVcGX3qqFV46vmVs2qmlE1u2paFb5qaRW5ilBF",
        "r2JVcas4VcIqcZWoanPVtqqDVUerrlRdq7pRdbPqcdWTKrgqVfW86n3V66p3VV+qPlZ9r/pV1STZLdkj2TeZk+yXzE0OTA5K",
        "Dk4OSY5IjkyOTs5Jzk4ik0uTiCQ6SUyqk9GkIxlOxpLxZF1yWXJdclfyaPJ8cl/ydPJK8lryejKVhJNPkzeTUHJS9afkx+SH",
        "ZOfqTtXNqztWt6puUt2sukN1i+rM6hHVPatzq/tXZ1cD1fOrR1fPq55WXVDNqOZXa6uLql9Uv6n+UN28plnN6+qMmiY1Q2oG",
        "1Gyt6VfTt2ZOTeeaDjUza6bXTKuZV7OghlpDq+HUoGtQNaQaZY23xl2zsUZeY6ipqllVs75mR83JmmM1B2r21uyvOV1zpeZ4",
        "zb2aGzU/ap7XvK15X/Onpkdtz9o+tZpafa251lbrqS2t9ddGaitqw7U1tatr19furd1Qu7mWGb9Ye7n2Su3V2pu1D2sf1z6q",
        "BWuf1b6sfV/7pfZb7ffan7W/an/X/qltWtes7h9t57rsumF10+oW1WHqcHXsOnodo45Zx6vj10nqRHW6OmWdtq6irrpuWd1I",
        "4hkhKcRRP0RXFv7n98t/+A///8VX3Mu7IOqJPHSeQx5QjOKdFfyM/OLNpQ9CQIjfiAbIDOREZD4ygvQhq5DlyEvIGagcVBrZ",
        "BzUPpUDNQpWjvqDuohahOega9GH0G3RnTDVmDeYo5gGmAbYptj9WiY1id2AfYdvUV+N8uPW4NK4ETyJwCZsIZwlnCG3r29XX",
        "EncQW5KwJDKJSmKTVpH2k/LJR8kjNXfJb8h9KGso+ylfKQOpWGr7+llUKXUvdR/1KjWbPobOp/9Df0ynMlwMH+Mx4xYji/mJ",
        "0Z45ngkwE8yOrDWsr2wGp4ZzmYPgNuB15k3mNeeN4PXh9edxeQQeidehXsWr5C3j7eAd4dXz2vAH/+TxD/AxgqP8hoI5giuC",
        "jvUCYaf6hBAWAiKxaJ5IJSoWwaKnotvi6RKKpEQil9yXZErdUrk0Jt0kvSL9If0k/S2dKKPIBsqmyI7IPPLd8q/yxoqmikEK",
        "l2Kjom1hZiGlcF7h/MLO9ccK/xZuVx5W9ld1qdepDqnOqW6rUqrrqqbqr6oB6iHqweoRapbaq65TN9TINXZttbZWm9Su0Xat",
        "n6fbiskuQhRxigxFgL5bfff6HvXl+p71Sf01wwtDr/rXhlpj7/oFZor5H/My820zpni+ZbmlT31DB8thcZxxfHMscO5yYl0k",
        "l9jVt36bK6s+u76p56ung2+8T+9b6zvse+LLqf/mw5ZaSj/4v/g7lGnL+tVfCfSvz63nhx6HBtR3Dg8M3w/fCT8Ovw2/Cz8N",
        "Pws3ibSLtIhMisyITIkgIqQIOjIxwo+sjegiRZEXkTuRe5GrkYH1tyJg5EYkN5od/RUZVN8nmo70jjaKKqKE6Kro6ejj6I/o",
        "qPK55QvKIxUPfw6ur4ltjeXFJ8dnx5fGkXF0HB8nJLiJIfVD6wdWDquvrURU3at6WKVJKpPB5PbkgWSDakWNuGZ4fffaa7X/",
        "Z08rsguzldmqbHW2JlubrcsuytZnw+mn6abpRun/3Pj/TYANwUZgBpgJNgabgE3BZmBzsAXYEmwFtgbbgG3BdmB7sAPYEewE",
        "dga7gF3BbmB3sAfYE+wF9gb7gH3BLDAbzAH7gf3BXHAAOBAcBA4Gh4BDwWHgcHAEOBIEwFHgaDAPHAOOBceB48EJ4ERwEjgZ",
        "nAJOBaeB08EZ4ExwFjgbnAPOBeeB88EF4EJwEbgYXAIuBREgEkSBaBADYkEciAfzQQJIBElgAUgGKSAVpIF0kAEyQRbIBjkg",
        "F+SBfFAACkERKAYloBSUgXJQARaCSlAFqkENqAV1YBGoBw2gETSBZrAYtIBW0AbaQQfoBF1gCegGPaAX9IGloB8sAwNgEAyB",
        "YTACRsFysAKMgXEwAVaCVWASrAZrwFqwDlwGLgdXgCvBVeBqcA24FlwHrgc3gBvBTeBmcAu4FdwGbgd3gDvBXeBucA/4D7gX",
        "3AfuBw+AB8FD4GHwCHgUPAYeB0+AJ8FT4GnwDHgWPAeeBy+AF8FL4GXwCngVvAZeB2+AN8Fb4G3wDngXvAfeBx+AD8FH4GPw",
        "CQiCEAiDKfAp+Ax8Dr4AX4KvwH/B1+Ab8C34DnwPfgA/gp/Az+AX8Cv4DfwO/gB/gvXgL/A3+Af8C6bBBlBDqBGUAWVCjaEm",
        "UFOoGdQcagG1hFpBraE2UFuoHdQe6gB1hDpBnaEuUFeoG9Qd6gH1hHpBvaE+UF8oC8qGcqB+UH8oFxoADYQGQYOhIdBQaBg0",
        "HBoBjYQAaBQ0GsqDxkBjoXHQeGgCNBGaBE2GpkBToWnQdGgGNBOaBc2G5kBzoXnQfGgBtBBaBC2GlkBLIQSEhFAQGsJAWAgH",
        "4aF8iAARIRJUAJEhCkSFaBAdYkBMiAWxIQ7EhXgQHxJAQkgEiSEJJIVkkBxSQIWQElJBakgDaSEdVATpIQNkhEyQGSqGLJAV",
        "skF2yAE5IRdUArkhD+SFfFAp5IfKoAAUhEJQGIpAUagcqoBiUBxKQJVQFZSEqqEaqBaqg5ZBy6EV0EpoFbQaWgOthdZB66EN",
        "0EZoE7QZ2gJthbZB26Ed0E5oF7Qb2gP9A+2F9kH7oQPQQegQdBg6Ah2FjkHHoRPQSegUdBo6A52FzkHnoQvQRegSdBm6Al2F",
        "rkHXoRvQTegWdBu6A92F7kH3oQfQQ+gR9Bh6AoEQBMFQCnoKPYOeQy+gl9Ar6F/oNfQGegu9g95DH6CP0CfoM/QF+gp9g75D",
        "P6CfUD30C/oN/YH+QmmoAdwQbgRnwJlwY7gJ3BRuBjeHW8At4VZwa7gN3BZuB7eHO8Ad4U5wZ7gL3BXuBneHe8A94V5wb7gP",
        "3BfOgrPhHLgf3B/OhQfAA+FB8GB4CDwUHgYPh0fAI2EAHgWPhvPgMfBYeBw8Hp4AT4QnwZPhKfBUeBo8HZ4Bz4RnwbPhOfBc",
        "eB48H14AL4QXwYvhJfBSGAEjYRSMhjEwFsbBeDgfJsBEmAQXwGSYAlNhGkyHGTATZsFsmANzYR7MhwWwEBbBYlgCS2EZLIcV",
        "cCGshFWwGtbAWlgHF8F62AAbYRNshothC2yFbbAddsBO2AWXwG7YA3thH1wK++EyOAAH4RAchiNwFC6HK+AYHIcTcCVcBSfh",
        "argGroXr4GXwcngFvBJeBa+G18Br4XXwengDvBHeBG+Gt8Bb4W3wdngHvBPeBe+G98D/wHvhffB++AB8ED4EH4aPwEfhY/Bx",
        "+AR8Ej4Fn4bPwGfhc/B5+AJ8Eb4EX4avwFfha/B1+AZ8E74F34bvwHfhe/B9+AH8EH4EP4afwCAMwTCcgp/Cz+Dn8Av4JfwK",
        "/hd+Db+B38Lv4PfwB/gj/An+DH+Bv8Lf4O/wD/gnXA//gn/Df+C/cBpukGqYapTKSGWmGqeapJqmmqWap1qkWqZapVqn2qTa",
        "ptql2qc6pDqmOqU6p7qkuqa6pbqneqR6pnqleqf6pPqmslLZqZxUv1T/VG5qQGpgalBqcGpIamhqWGp4akRqZApIjUqNTuWl",
        "xqTGpsalxqcmpCamJqUmp6akpqampaanZqRmpmalZqfmpOam5qXmpxakFqYWpRanlqSWphApZOr/aOce2sVAtCCKxrad3Bvb",
        "tm3btm3btm3bts1TVSe2+UZv1tOe9Jf9M9ZgV7LKVsWqWjWrbjWsptWy2lbH6lo9q28NrKE1ssbWxJpaM2tuLayltbLW1sba",
        "Wjtrbx2so3WyztbFulo36249rKf1st7Wx/paP+tvA2ygDbLBNsSG2jAbbiNspI2y0TbGxto4G28TbKJNssk2xabaNJtuM2ym",
        "zbLZNsfm2jybbwtsoS2yxbbEltoyW24rbKWtstW2xtbaOltvG2yjbbLNtsW22jbbbjtsp+2y3bbH9to+228H7KAdssN2xI7a",
        "MTtuJ+yknbLTdsbO2jk7bxfsol2yy3bFrto1u2437Kbdstt2x+7aPbtvD+yhPbLH9sTMYDSZ21N7Zs/thb20V/ba3thbe2fv",
        "7YN9tE/22b7YV/tm3+2H/bRf9tv+WBAERTAERwiERCiERhiERTiERwRERCRERhRERTRERwzERCzERhzERTzERwIkRCIkRhIE",
        "IBBJkQzJkQIpkQqpkQZpkQ7pkQEZkQmZkQVZkQ3ZkQM5kQu5kQd5kQ/5UQAFUQiFUQRFUQzFUQIlUQqlUQZlUQ7lUQEVUQmV",
        "UQVVUQ3VUQM1UQu1UQd1UQ/10QAN0QiN0QRN0QzN0QIt0Qqt0QZt0Q7t0QEd0Qmd0QVd0Q3d0QM90Qu90Qd90Q/9MQADMQiD",
        "MQRDMQzDMQIjMQqjMQZjMQ7jMQETMQmTMQVTMQ3TMQMzMQuzMQdzMQ/zsQALsQiLsQRLsQzLsQIrsQqrsQZrsQ7rsQEbsQmb",
        "sQVbsQ3bsQM7sQu7sQd7sQ/7cQAHcQiHcQRHcQzHcQIncQqncQZncQ7ncQEXcQmXcQVXcQ3XcQM3cQu3cQd3cQ/38QAP8QiP",
        "8QQGgBAcT/EMz/ECL/EKr/EGb/EO7/EBH/EJn/EFX/EN3/EDP/ELv/EHQRiUwRicIRiSoRiaYRiW4RieERiRkRiZURiV0Rid",
        "MRiTsRibcRiX8RifCZiQiZiYSRjAQCZlMiZnCqZkKqZmGqZlOqZnBmZkJmZmFmZlNmZnDuZkLuZmHuZlPuZnARZkIRZmERZl",
        "MRZnCZZkKZZmGZZlOZZnBVZkJVZmFVZlNVZnDdZkLdZmHdZlPdZnAzZkIzZmEzZlMzZnC7ZkK7ZmG7ZlO7ZnB3ZkJ3ZmF3Zl",
        "N3ZnD/ZkL/ZmH/ZlP/bnAA7kIA7mEA7lMA7nCI7kKI7mGI7lOI7nBE7kJE7mFE7lNE7nDM7kLM7mHM7lPM7nAi7kIi7mEi7l",
        "Mi7nCq7kKq7mGq7lOq7nBm7kJm7mFm7lNm7nDu7kLu7mHu7lPu7nAR7kIR7mER7lMR7nCZ7kKZ7mGZ7lOZ7nBV7kJV7mFV7l",
        "NV7nDd7kLd7mHd7lPd7nAz7kIz7mExpBUnQ+5TM+5wu+5Cu+5hu+5Tu+5wd+5Cd+5hd+5Td+5w/+5C/+5h8GUVAFU3CFUEiF",
        "UmiFUViFU3hFUERFUmRFUVRFU3TFUEzFUmzFUVzFU3wlUEIlUmIlUYAClVTJlFwplFKplFpplFbplF4ZlFGZlFlZlFXZlF05",
        "lFO5lFt5lFf5lF8FVFCFVFhFVFTFVFwlVFKlVFplVFblVF4VVFGVVFlVVFXVVF01VFO1VFt1VFf1VF8N1FCN1FhN1FTN1Fwt",
        "1FKt1Fpt1Fbt1F4d1FGd1Fld1FXd1F091FO91Ft91Ff91F8DNFCDNFhDNFTDNFwjNFKjNFpjNFbjNF4TNFGTNFlTNFXTNF0z",
        "NFOzNFtzNFfzNF8LtFCLtFhLtFTLtFwrtFKrtFprtFbrtF4btFGbtFlbtFXbtF07tFO7tFt7tFf7tF8HdFCHdFhHdFTHdFwn",
        "dFKndFpndFbndF4XdFGXdFlXdFXXdF03dFO3dFt3dFf3dF8P9FCP9FhPZIIoyfVUz/RcL/RSr/Rab/RW7/ReH/RRn/RZX/RV",
        "3/RdP/RTv/RbfxTEg3owD+4hPKSH8tAexsN6OA/vETyiR/LIHsWjejSP7jE8psfy2B7H43o8j+8JPKEn8sSexAM80JN6Mk/u",
        "KTylp/LUnsbTejpP7xk8o2fyzJ7Fs3o2z+45PKfn8tyex/N6Ps/vBbygF/LCXsSLejEv7iW8pJfy0l7Gy3o5L+8VvKJX8spe",
        "xat6Na/uNbym/5Mh/NPT6v+ukDlLrICAgOyBfz3tr6f91zztb/9e/wMXKemZIFgAAA==");

    /// <summary>
    /// [TryDecodeStrict] バイト列を Shift_JIS (CP932) として厳格にデコードします。不正バイト列は <see langword="false"/> を返します。
    /// </summary>
    /// <param name="bytes">入力バイト列。</param>
    /// <param name="text">デコード結果文字列。</param>
    /// <returns>全バイトが有効な Shift_JIS であれば <see langword="true"/>。</returns>
    public static bool TryDecodeStrict(ReadOnlySpan<byte> bytes, out string text)
    {
        char[] table = DoubleByteTable.Value;
        var sb = new StringBuilder(bytes.Length);
        int i = 0;

        while (i < bytes.Length)
        {
            byte b1 = bytes[i++];
            if (b1 < 0x80)
            {
                sb.Append((char)b1);
                continue;
            }

            if (b1 is >= 0xA1 and <= 0xDF)
            {
                sb.Append((char)(0xFF61 + (b1 - 0xA1)));
                continue;
            }

            int leadIndex = b1 switch
            {
                >= 0x81 and <= 0x9F => b1 - 0x81,
                >= 0xE0 and <= 0xFC => 31 + (b1 - 0xE0),
                _ => -1,
            };

            if (leadIndex < 0 || i >= bytes.Length)
            {
                text = string.Empty;
                return false;
            }

            byte b2 = bytes[i++];
            int trailIndex = b2 switch
            {
                >= 0x40 and <= 0x7E => b2 - 0x40,
                >= 0x80 and <= 0xFC => b2 - 0x41,
                _ => -1,
            };

            if (trailIndex < 0)
            {
                text = string.Empty;
                return false;
            }

            char mapped = table[(leadIndex * TrailCount) + trailIndex];
            if (mapped == '\0')
            {
                text = string.Empty;
                return false;
            }

            sb.Append(mapped);
        }

        text = sb.ToString();
        return true;
    }

    /// <summary>
    /// [LoadTable] GZip + Base64 圧縮済みの CP932 変換テーブルを展開します。
    /// </summary>
    /// <returns>60 x 188 要素の UTF-16 文字配列。</returns>
    private static char[] LoadTable()
    {
        byte[] compressed = Convert.FromBase64String(CompressedTableBase64);
        using var input = new MemoryStream(compressed, writable: false);
        using var gzip = new GZipStream(input, CompressionMode.Decompress);
        byte[] raw = new byte[LeadCount * TrailCount * 2];
        gzip.ReadExactly(raw);

        var chars = new char[LeadCount * TrailCount];
        for (int idx = 0; idx < chars.Length; idx++)
        {
            chars[idx] = (char)(raw[idx * 2] | (raw[(idx * 2) + 1] << 8));
        }

        return chars;
    }
}
