"""Writes the encrypted test PDFs in this folder. Needs pypdf (tested with 6.16.2).

Each PDF has one blank page and one embedded file, factur-x.xml. Most contain b"<invoice/>" and
are encrypted with an owner password only, so anyone may open them without a password, as ZUGFeRD
PDFs sometimes are. encrypted-user-password.pdf needs the password "secret" to open, and
encrypted-kosit-invoice.pdf holds a real KoSIT CII invoice from tests/corpus. Run it from this
folder: python make_encrypted.py
"""
import re

from pypdf import PdfWriter

CONTENT = b"<invoice/>"


KOSIT_INVOICE = "../../corpus/kosit/business-cases/standard/01.01a-INVOICE_uncefact.xml"


def write(path, algorithm, content=CONTENT, user_password=""):
    writer = PdfWriter()
    writer.add_blank_page(100, 100)
    writer.add_attachment("factur-x.xml", content)
    writer.encrypt(user_password=user_password, owner_password="owner", algorithm=algorithm)
    writer.write(path)


write("encrypted-rc4-128.pdf", "RC4-128")
write("encrypted-aes-128.pdf", "AES-128")
write("encrypted-aes-256.pdf", "AES-256")
write("encrypted-user-password.pdf", "AES-256", user_password="secret")
with open(KOSIT_INVOICE, "rb") as f:
    write("encrypted-kosit-invoice.pdf", "AES-256", content=f.read())

# The same AES-128 file with the encryption dictionary written straight into the trailer instead of
# as an object of its own. The trailer comes after the xref table, so no offset moves.
with open("encrypted-aes-128.pdf", "rb") as f:
    pdf = f.read()
number = re.search(rb"/Encrypt (\d+) 0 R", pdf).group(1)
dictionary = re.search(rb"\n" + number + rb" 0 obj\s*(<<.*?>>)\s*endobj", pdf, re.S).group(1)
trailer_at = pdf.rindex(b"trailer")
pdf = pdf[:trailer_at] + pdf[trailer_at:].replace(b"/Encrypt " + number + b" 0 R", b"/Encrypt " + dictionary)
with open("encrypted-direct-dictionary.pdf", "wb") as f:
    f.write(pdf)
