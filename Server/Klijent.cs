using System.Net.Sockets;

namespace Server
{
    // Podaci o jednoj TCP vezi
    class Klijent
    {
        public Socket Uticnica { get; set; }
        // Uloga i korisnicko ime su poznati tek posle prijave preko TCP-a
        public string Uloga { get; set; }
        public string KorisnickoIme { get; set; }
    }
}
