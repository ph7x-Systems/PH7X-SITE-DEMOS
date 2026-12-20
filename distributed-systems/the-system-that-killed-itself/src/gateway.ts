import http from 'node:http'
import amqp from 'amqplib'
import {createClient} from 'redis'
import {BasicTracerProvider} from '@opentelemetry/sdk-trace-base'

type Policy = {
  pool: number, tries: number, timeout: number, bound: number, cool: number,
  cache: string, fault: boolean, rescue: boolean, expire: boolean
}
type Result = 'ok' | 'timeout' | 'shed' | 'open'
const key = process.env.LAB_KEY
const cache = createClient({url: 'redis://127.0.0.1:56386', password: key})
await cache.connect()
const connection = await amqp.connect('amqp://lab:' + key + '@127.0.0.1:55676')
const channel = await connection.createChannel()
const {queue} = await channel.assertQueue('', {exclusive:true})
await channel.prefetch(12)
const tracer = new BasicTracerProvider().getTracer('quote')
let cfg: Policy
let start = 0, closedUntil = 0, streak = 0, sequence = 0
let flight: Promise<Result> | undefined
const pending = new Map<number, (s: Result) => void>()
const now = () => performance.now() - start
const attempts: number[][] = []
const rescued = () => cfg.rescue && now() >= 5000

await channel.consume(queue, async message => {
  if (!message) return
  const i = Number(message.content)
  const row = attempts[i]
  const span = tracer.startSpan('consume')
  row[3] = now()
  const expired = row[3] - row[2] >= cfg.timeout
  if (!(expired && (cfg.expire || rescued()))) {
    const delay = cfg.fault && row[3] >= 2000 && row[3] < 3000 ? 100 : 25
    const response = await fetch('http://127.0.0.1:51436/quote/' + cfg.pool + '/' + delay)
    const result = await response.json()
    if (result.price !== 42) throw Error('Bad quote')
    row[4] = delay
    row[5] = result.wait
    row[6] = result.held
  }
  row[7] = now()
  span.end()
  const [s, ns] = (span as any).duration
  row[8] = s * 1000 + ns / 1e6
  row[9] = +(!expired && row[7] - row[2] < cfg.timeout)
  channel.ack(message)
  pending.get(i)!(row[9] ? 'ok' : 'timeout')
  pending.delete(i)
})

async function quote(id: number): Promise<Result> {
  if (now() < closedUntil) return 'open'
  for (let n = 1; n <= cfg.tries; n++) {
    if (cfg.bound && pending.size >= cfg.bound) return 'shed'
    const i = attempts.length
    attempts.push([id,n,now(),0,0,0,0,0,0,0])
    const status = await new Promise<Result>(resolve => {
      const timer = setTimeout(() => resolve('timeout'), cfg.timeout)
      pending.set(i, result => {clearTimeout(timer); resolve(result)})
      channel.sendToQueue(queue, Buffer.from(String(i)))
    })
    if (status === 'ok') {streak = 0; return status}
    if (cfg.cool && ++streak >= 4) {
      closedUntil = now() + cfg.cool
      streak = 0
      return 'timeout'
    }
    if (rescued()) break
  }
  return 'timeout'
}

async function refill(id: number) {
  const result = await quote(id)
  if (result === 'ok') await cache.set('price', '42')
  return result
}

http.createServer(async (req,res) => {
  const send = (o: unknown) => res.end(JSON.stringify(o))
  if (req.url === '/health') return send([now(),pending.size,(await channel.checkQueue(queue)).messageCount])
  if (req.url === '/raw') return send(attempts)
  if (req.url === '/reset' && req.method === 'POST' && !pending.size) {
    let data = ''
    for await (const chunk of req) data += chunk
    cfg = JSON.parse(data)
    await cache.set('price', '42')
    sequence = streak = closedUntil = attempts.length = 0
    start = performance.now()
    if (cfg.cache) setTimeout(() => cache.del('price'),2000)
    return send(start)
  }
  if (req.url !== '/price' || !cfg) return res.writeHead(404).end()
  const id = ++sequence
  const t = now()
  let mode = 'off', result: Result
  if (!cfg.cache) result = await quote(id)
  else if (await cache.get('price')) {mode = 'hit'; result = 'ok'}
  else if (cfg.cache === 'shared' && flight) {mode = 'join'; result = await flight}
  else {
    mode = 'miss'
    if (cfg.cache === 'shared') {
      flight = refill(id).finally(() => {flight = undefined})
      result = await flight
    } else result = await refill(id)
  }
  send([id,t,now(),result,mode])
}).listen(51437,'127.0.0.1')
