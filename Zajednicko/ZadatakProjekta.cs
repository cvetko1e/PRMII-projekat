using System;

namespace Zajednicko
{
    [Serializable]
    public class ZadatakProjekta
    {
        public string Naziv { get; set; }
        public string Zaposleni { get; set; }
        public StatusZadatka Status { get; set; }
        public DateTime Rok { get; set; }
        // Manji broj znaci veci prioritet
        public int Prioritet { get; set; }
        // Opciono, zaposleni ga dodaje kada zavrsi zadatak
        public string Komentar { get; set; }

        // Do isteka roka je ostao jedan dan ili dva dana
        public bool BlizuRoka()
        {
            int brojDana = (Rok.Date - DateTime.Today).Days;
            return brojDana == 1 || brojDana == 2;
        }

        public string NazivStatusa()
        {
            if (Status == StatusZadatka.NaCekanju)
                return "Na cekanju";
            if (Status == StatusZadatka.UToku)
                return "U toku";
            return "Zavrsen";
        }
    }
}
