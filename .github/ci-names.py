import sys,xml.etree.ElementTree as ET,base64,zlib,json
file,variant,shard=sys.argv[1:]
root=ET.parse(file).getroot()
methods={}
for item in root.findall('./{*}TestDefinitions/{*}UnitTest'):
    m=item.find('{*}TestMethod')
    methods[item.attrib['id']]=(m.attrib['className'],m.attrib['name'])
tests=[]
for result in root.findall('./{*}Results/{*}UnitTestResult'):
    attr=result.attrib
    tests.append((*methods[attr['testId']],attr['testName'],attr['outcome']))
assert tests
encoded=base64.b64encode(zlib.compress(json.dumps(sorted(tests)).encode())).decode()
for i in range(0,len(encoded),3000):
    print('IDENTITIES',variant,shard,i,encoded[i:i+3000])
