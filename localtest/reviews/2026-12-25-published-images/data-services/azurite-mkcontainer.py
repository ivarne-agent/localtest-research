# Create a blob container in Azurite with Shared Key auth (devstoreaccount1's published development key).
import base64,hashlib,hmac,sys,urllib.request,email.utils
host,container=sys.argv[1],sys.argv[2]
acct="devstoreaccount1"; key=base64.b64decode("Eby8vdM02xNOcqFlqUwJPLlmEtlCDXJ1OUzFT50uSRZ6IFsuFq2UVErCz4I6tq/K1SZFPTOtr/KBHBeksoGMGw==")
date=email.utils.formatdate(usegmt=True); ver="2021-08-06"
canon_headers=f"x-ms-date:{date}\nx-ms-version:{ver}\n"
canon_res=f"/{acct}/{acct}/{container}\nrestype:container"
sts="PUT\n\n\n\n\n\n\n\n\n\n\n\n"+canon_headers+canon_res
sig=base64.b64encode(hmac.new(key,sts.encode(),hashlib.sha256).digest()).decode()
import http.client
h,port=host.split(":")
c=http.client.HTTPConnection(h,int(port)); c.putrequest("PUT",f"/{acct}/{container}?restype=container",skip_accept_encoding=True)
for k,v in {"x-ms-date":date,"x-ms-version":ver,"Authorization":f"SharedKey {acct}:{sig}","Content-Length":"0"}.items(): c.putheader(k,v)
c.endheaders(); r=c.getresponse(); print(r.status, r.read()[:200])
