const http=require('node:http'), fs=require('node:fs'),path=require('node:path'),{spawn}=require('node:child_process'),assert=require('node:assert/strict')
const temp=fs.mkdtempSync(require('node:path').join(require('node:os').tmpdir(),'test-http-'))
const server=http.createServer((req,res)=>{
 if(req.url==='/slow')return setTimeout(()=>res.end('late'),400)
 let body=''
 req.setEncoding('utf8')
 req.on('data',x=>body+=x).on('end',()=>{
 res.statusCode=req.url==='/missing'?404:200
 res.end(JSON.stringify({method:req.method,body,auth:req.headers.authorization||''}))
 })
})
server.listen(0,'127.0.0.1',()=>{
 const url='http://127.0.0.1:'+server.address().port
 fs.writeFileSync(temp+'/sample.kz',`+ requests testing json maps files
set url "${url}"
set data map()
put(data, "title", "hello")
expect(get(url).status, 200)
expect(get(url+"/missing").ok, false)
expect(fromJson(post(url,data).body).method, "POST")
expect(fromJson(put(url,data).body).method, "PUT")
expect(fromJson(patch(url,data).body).method, "PATCH")
expect(fromJson(delete(url).body).method, "DELETE")
set headers map()
put(headers, "Authorization", env("KAZE_FIXTURE"))
set reply request("GET", url, null, headers, 5000)
expect(fromJson(reply.body).auth, "fixture")
writeFile("sample.txt","Kaze")
expect(fromJson(upload(url,"sample.txt").body).body,"Kaze")
expect(download(url,"response.json").ok,true)
expect(fromJson(readFile("response.json")).method,"GET")
async fn fetch(address) { return get(address) }
set job fetch(url)
set answer await job
expect(answer.status,200)
set timed false
try { request("GET",url+"/slow",null,null,40) } catch why { set timed true }
expect(timed,true)
print "Requests passed" endl
`)
 const proc=spawn(process.argv[2]||'./kaze-language.exe',['--run',temp+'/sample.kz'],{env:{...process.env,KAZE_FIXTURE:'fixture'},timeout:15000})
 proc.stdout.pipe(process.stdout);proc.stderr.pipe(process.stderr)
 proc.on('close',code=>{server.close();assert.equal(code,0)})
})
